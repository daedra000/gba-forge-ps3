// A small FTP client for a PS3 running webMAN MOD (its FTP server on port 21 takes any login):
// enough to upload, download, rename and delete files, make folders and see what's there. No
// packages (FtpWebRequest is obsolete): a TcpClient, passive mode, binary.
//
// Every wait has a limit: a PS3 that stops answering (webMAN stuck, the console asleep, the
// network gone) is a Ps3Exception after TimeoutMs, never a window waiting forever. (Socket
// timeouts only apply to blocking calls, so each async read and write carries its own.)
using System.Net.Sockets;
using System.Text;

namespace GBAForge.Core;

public sealed class Ps3Ftp : IDisposable
{
    readonly TcpClient control = new();
    StreamReader? reader;
    NetworkStream? stream;
    readonly string host;
    const int TimeoutMs = 8000;
    const int ReplyAfterDataMs = 60000;		// (a 32 MB file's "226 stored" can come a while after its last byte)

    public Ps3Ftp(string host) { this.host = host; }

    public async Task Connect(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeoutMs);
        try { await control.ConnectAsync(host, 21, cts.Token); }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            ct.ThrowIfCancellationRequested();
            throw new Ps3Exception(L.T("No FTP server at {0}:21. Is the PS3 on, on this network, with webMAN MOD running?", host));
        }
        control.ReceiveTimeout = control.SendTimeout = TimeoutMs;
        stream = control.GetStream();
        reader = new StreamReader(stream, Encoding.UTF8);
        Expect(await Reply(), 220, "greeting");
        var user = await Command("USER anonymous");
        if (user.code == 331) Expect(await Command("PASS gbaforge"), 230, "login");
        else Expect(user, 230, "login");
        Expect(await Command("TYPE I"), 200, "binary mode");
    }

    static Ps3Exception Stopped(int ms) =>
        new(L.T("The PS3 stopped answering (nothing for {0} s). Check that it's on and webMAN MOD is running, then try again.", ms / 1000));

    async Task<(int code, string text)> Reply(int timeoutMs = TimeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        try { return await ReplyCore(cts.Token); }
        catch (OperationCanceledException) { throw Stopped(timeoutMs); }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            throw new Ps3Exception(L.T("The PS3 closed the FTP connection ({0}). Try again; if it keeps happening, restart webMAN MOD or the PS3.", e.Message.TrimEnd('.')));
        }
    }

    async Task<(int code, string text)> ReplyCore(CancellationToken ct)
    {
        string? line = await reader!.ReadLineAsync(ct);
        if (line == null || line.Length < 3 || !int.TryParse(line[..3], out int code)) throw new Ps3Exception(L.T("The PS3's FTP server closed the connection."));
        var all = new StringBuilder(line);
        if (line.Length > 3 && line[3] == '-')		// a multi-line reply ends with "123 "
            while ((line = await reader.ReadLineAsync(ct)) != null)
            {
                all.Append('\n').Append(line);
                if (line.Length >= 4 && line.StartsWith(code.ToString()) && line[3] == ' ') break;
            }
        return (code, all.ToString());
    }

    async Task<(int code, string text)> Command(string cmd)
    {
        byte[] b = Encoding.UTF8.GetBytes(cmd + "\r\n");
        using var cts = new CancellationTokenSource(TimeoutMs);
        try { await stream!.WriteAsync(b, cts.Token); }
        catch (OperationCanceledException) { throw Stopped(TimeoutMs); }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            throw new Ps3Exception(L.T("The PS3 closed the FTP connection ({0}).", e.Message.TrimEnd('.')));
        }
        return await Reply();
    }

    static void Expect((int code, string text) r, int want, string what)
    {
        if (r.code != want) throw new Ps3Exception(L.T("The PS3's FTP server refused the {0}: {1}", what, r.text));
    }

    public async Task<bool> DirectoryExists(string path) => (await Command($"CWD {path}")).code == 250;

    public async Task MakeDirectory(string path)
    {
        if (await DirectoryExists(path)) return;
        var r = await Command($"MKD {path}");
        if (r.code != 257 && !await DirectoryExists(path)) throw new Ps3Exception(L.T("Couldn't make {0} on the PS3: {1}", path, r.text));
    }

    public async Task<long> Size(string path)
    {
        var r = await Command($"SIZE {path}");
        return r.code == 213 && r.text.Length > 4 && long.TryParse(r.text[4..].Trim(), out long n) ? n : -1;
    }

    /// <summary>Deletes a file; false if it wasn't there (or couldn't be deleted).</summary>
    public async Task<bool> Delete(string path) => (await Command($"DELE {path}")).code is 250 or 200;

    /// <summary>Renames a file (the PS3 won't rename over one that exists: delete that first).</summary>
    public async Task Rename(string from, string to)
    {
        Expect(await Command($"RNFR {from}"), 350, $"rename of {from}");
        Expect(await Command($"RNTO {to}"), 250, $"rename to {to}");
    }

    async Task<TcpClient> Passive()
    {
        var r = await Command("PASV");
        Expect(r, 227, "passive mode");
        // "227 Entering Passive Mode (h1,h2,h3,h4,p1,p2)"
        int a = r.text.IndexOf('('), z = a < 0 ? -1 : r.text.IndexOf(')', a + 1);
        int[]? n = null;
        if (z > a + 1)
        {
            var parts = r.text[(a + 1)..z].Split(',');
            if (parts.Length == 6 && parts.All(p => int.TryParse(p.Trim(), out int v) && v is >= 0 and <= 255))
                n = parts.Select(p => int.Parse(p.Trim())).ToArray();
        }
        if (n == null) throw new Ps3Exception(L.T("The PS3's FTP server refused the {0}: {1}", "passive mode", r.text));
        var data = new TcpClient();
        // (the address the PS3 names is its own: use the one we reached it on, in case of NAT)
        using var cts = new CancellationTokenSource(TimeoutMs);
        try { await data.ConnectAsync(host, n[4] * 256 + n[5], cts.Token); }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            data.Dispose();
            throw new Ps3Exception(L.T("The PS3 didn't accept the data connection ({0}).", e.Message));
        }
        return data;
    }

    /// <summary>Uploads data to an absolute path, reporting 0..1.</summary>
    public async Task Upload(string path, byte[] data, Action<double>? progress = null, CancellationToken ct = default)
    {
        using var conn = await Passive();
        var r = await Command($"STOR {path}");
        if (r.code != 150 && r.code != 125) throw new Ps3Exception(L.T("The PS3 refused to receive {0}: {1}", path, r.text));
        try { await SendData(conn, data, progress, ct); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Stopped(TimeoutMs); }
        catch (Exception e) when (e is IOException or SocketException)
        {
            throw new Ps3Exception(L.T("Sending {0} to the PS3 was cut off ({1}).", path, e.Message.TrimEnd('.')));
        }
        Expect(await Reply(ReplyAfterDataMs), 226, $"upload of {path}");
    }

    static async Task SendData(TcpClient conn, byte[] data, Action<double>? progress, CancellationToken ct)
    {
        var ds = conn.GetStream();
        const int chunk = 256 * 1024;
        for (int p = 0; p < data.Length; p += chunk)
        {
            int n = Math.Min(chunk, data.Length - p);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeoutMs);		// (each chunk: a stalled PS3 is noticed, a slow one isn't cut off)
            await ds.WriteAsync(data.AsMemory(p, n), cts.Token);
            progress?.Invoke((double)(p + n) / data.Length);
        }
        await ds.FlushAsync(ct);
        // a graceful end: "no more data", then wait for the server to close its side. Closing at
        // once could drop the last bytes still in flight (a cut-short file: found by the tests)
        conn.Client.Shutdown(SocketShutdown.Send);
        var sink = new byte[256];
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            cts.CancelAfter(TimeoutMs);
            try { while (await ds.ReadAsync(sink, cts.Token) > 0) { } }
            catch (IOException) { }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }		// (its reply says whether it all arrived)
        }
        ds.Dispose();
        conn.Close();
    }

    /// <summary>A file's bytes (at most max of them), or null if it isn't there.</summary>
    public async Task<byte[]?> Download(string path, int max, CancellationToken ct = default)
    {
        using var conn = await Passive();
        var r = await Command($"RETR {path}");
        if (r.code != 150 && r.code != 125) return null;
        var ms = new MemoryStream();
        var ds = conn.GetStream();
        var buf = new byte[64 * 1024];
        try
        {
            while (true)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeoutMs);
                int got = await ds.ReadAsync(buf, cts.Token);
                if (got == 0) break;
                if (ms.Length + got > max) throw new Ps3Exception(L.T("{0} on the PS3 is bigger than expected.", path));
                ms.Write(buf, 0, got);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Stopped(TimeoutMs); }
        catch (Exception e) when (e is IOException or SocketException) { throw new Ps3Exception(L.T("The PS3 closed the FTP connection ({0}).", e.Message.TrimEnd('.'))); }
        conn.Close();
        Expect(await Reply(), 226, $"download of {path}");
        return ms.ToArray();
    }

    public void Dispose()
    {
        try { stream?.Write(Encoding.ASCII.GetBytes("QUIT\r\n")); } catch (Exception) { }
        control.Dispose();
    }
}

public sealed class Ps3Exception : Exception
{
    public Ps3Exception(string message) : base(message) { }
}
