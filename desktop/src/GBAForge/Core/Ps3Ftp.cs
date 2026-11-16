// A small FTP client for a PS3 running webMAN MOD (its FTP server on port 21 takes any login):
// enough to upload, download, rename and delete files, make folders and see what's there. No
// packages (FtpWebRequest is obsolete): a TcpClient, passive mode, binary.
//
// Every wait has a limit: a PS3 that stops answering (webMAN stuck, the console asleep, the
// network gone) is a Ps3Exception after TimeoutMs, never a window waiting forever. (Socket
// timeouts only apply to blocking calls, so each async read and write carries its own.)
//
// A command or transfer that fails part way (a timeout, a cut connection, a cancel) leaves the
// control connection out of step (a reply still to come, a reader cut off mid-line): it's closed,
// and the next command connects again, so it never reads an earlier command's reply as its own.
using System.Net.Sockets;
using System.Text;

namespace GBAForge.Core;

public sealed class Ps3Ftp : IDisposable
{
    TcpClient control = new();
    StreamReader? reader;
    NetworkStream? stream;
    readonly string host;
    const int TimeoutMs = 8000;
    const int ReplyAfterDataMs = 60000;		// (a 32 MB file's "226 stored" can come a while after its last byte)

    public Ps3Ftp(string host) { this.host = host; }

    public async Task Connect(CancellationToken ct = default)
    {
        Drop();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeoutMs);
        try { await control.ConnectAsync(host, 21, cts.Token); }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            // (a connect that failed or was given up on leaves its socket unusable - a cancelled one
            // disposed: a new one for the next try)
            try { control.Dispose(); } catch (Exception) { }
            control = new TcpClient();
            ct.ThrowIfCancellationRequested();
            throw new Ps3Exception(L.T("No FTP server at {0}:21. Is the PS3 on, on this network, with webMAN MOD running?", host));
        }
        control.ReceiveTimeout = control.SendTimeout = TimeoutMs;
        stream = control.GetStream();
        reader = new StreamReader(stream, Encoding.UTF8);
        try
        {
            Expect(await Reply(), 220, L.T("greeting"));
            var user = await Command("USER anonymous");
            if (user.code == 331) Expect(await Command("PASS gbaforge"), 230, L.T("login"));
            else Expect(user, 230, L.T("login"));
            Expect(await Command("TYPE I"), 200, L.T("binary mode"));
        }
        catch (Exception) { Drop(); throw; }
    }

    /// <summary>Closes the control connection: the next command connects again.</summary>
    void Drop()
    {
        bool was = stream != null;
        stream = null;
        reader = null;
        if (!was && !control.Connected) return;
        try { control.Dispose(); } catch (Exception) { }
        control = new TcpClient();
    }

    static Ps3Exception Stopped(int ms) =>
        new(L.T("The PS3 stopped answering (nothing for {0} s). Check that it's on and webMAN MOD is running, then try again.", ms / 1000));

    async Task<(int code, string text)> Reply(int timeoutMs = TimeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        // (a reply not read whole, or not at all: the next one can't be trusted, so the connection goes)
        try { return await ReplyLines(cts.Token); }
        catch (OperationCanceledException) { Drop(); throw Stopped(timeoutMs); }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            Drop();
            throw new Ps3Exception(L.T("The PS3 closed the FTP connection ({0}). Try again; if it keeps happening, restart webMAN MOD or the PS3.", e.Message.TrimEnd('.')));
        }
        catch (Exception) { Drop(); throw; }
    }

    async Task<(int code, string text)> ReplyLines(CancellationToken ct)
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
        if (stream == null) await Connect();		// (closed after a failure: a fresh connection)
        byte[] b = Encoding.UTF8.GetBytes(cmd + "\r\n");
        using var cts = new CancellationTokenSource(TimeoutMs);
        try { await stream!.WriteAsync(b, cts.Token); }
        catch (OperationCanceledException) { Drop(); throw Stopped(TimeoutMs); }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            Drop();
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
        Expect(await Command($"RNFR {from}"), 350, L.T("rename of {0}", from));
        Expect(await Command($"RNTO {to}"), 250, L.T("rename to {0}", to));
    }

    async Task<TcpClient> Passive()
    {
        var r = await Command("PASV");
        Expect(r, 227, L.T("passive mode"));
        // "227 Entering Passive Mode (h1,h2,h3,h4,p1,p2)"
        int a = r.text.IndexOf('('), z = a < 0 ? -1 : r.text.IndexOf(')', a + 1);
        int[]? n = null;
        if (z > a + 1)
        {
            var parts = r.text[(a + 1)..z].Split(',');
            if (parts.Length == 6 && parts.All(p => int.TryParse(p.Trim(), out int v) && v is >= 0 and <= 255))
                n = parts.Select(p => int.Parse(p.Trim())).ToArray();
        }
        if (n == null) throw new Ps3Exception(L.T("The PS3's FTP server refused the {0}: {1}", L.T("passive mode"), r.text));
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
        try
        {
            try { await SendData(conn, data, progress, ct); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Stopped(TimeoutMs); }
            catch (Exception e) when (e is IOException or SocketException)
            {
                throw new Ps3Exception(L.T("Sending {0} to the PS3 was cut off ({1}).", path, e.Message.TrimEnd('.')));
            }
            Expect(await Reply(ReplyAfterDataMs), 226, L.T("upload of {0}", path));
        }
        catch (Exception) { Drop(); throw; }		// (its 226 or 426 still to come: the next command would read it)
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
    public Task<byte[]?> Download(string path, int max, CancellationToken ct = default) => Fetch($"RETR {path}", path, max, ct);

    /// <summary>The names in a folder (its files and folders), or null if it isn't there. NLST, or LIST's
    /// last field where a server has no NLST.</summary>
    public async Task<List<string>?> ListNames(string dir, CancellationToken ct = default)
    {
        bool plain = true;
        byte[]? data = await Fetch($"NLST {dir}", dir, 4 << 20, ct);
        if (data == null) { plain = false; data = await Fetch($"LIST {dir}", dir, 4 << 20, ct); }
        if (data == null) return null;
        var names = new List<string>();
        foreach (var raw in Encoding.UTF8.GetString(data).Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            string name = line;
            if (!plain)		// "drwxr-xr-x 1 root root 512 Jan 1 00:00 NAME": the name is all after the 8th field
            {
                var f = line.Split(' ', 9, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 9) continue;
                name = f[8];
            }
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name[(slash + 1)..];		// (some servers name the path too)
            if (name is not ("" or "." or "..")) names.Add(name);
        }
        return names;
    }

    /// <summary>Removes an empty folder; false if it couldn't.</summary>
    public async Task<bool> RemoveDirectory(string path) => (await Command($"RMD {path}")).code is 250 or 200;

    /// <summary>A folder and everything in it, deleted (files, then each folder once it's empty).</summary>
    public async Task DeleteTree(string dir, CancellationToken ct = default)
    {
        var names = await ListNames(dir, ct) ?? throw new Ps3Exception(L.T("Couldn't read {0} on the PS3.", dir));
        foreach (var name in names)
        {
            ct.ThrowIfCancellationRequested();
            string path = $"{dir}/{name}";
            if (await DirectoryExists(path)) await DeleteTree(path, ct);
            else if (!await Delete(path)) throw new Ps3Exception(L.T("Couldn't delete {0} on the PS3.", path));
        }
        if (!await RemoveDirectory(dir)) throw new Ps3Exception(L.T("Couldn't delete {0} on the PS3.", dir));
    }

    // a command whose answer comes over a data connection (RETR, NLST, LIST): its bytes, at most max;
    // null if the server says there's nothing (no such file or folder, or no such command)
    async Task<byte[]?> Fetch(string command, string path, int max, CancellationToken ct)
    {
        using var conn = await Passive();
        var r = await Command(command);
        if (r.code != 150 && r.code != 125) return null;
        var ms = new MemoryStream();
        var ds = conn.GetStream();
        var buf = new byte[64 * 1024];
        try
        {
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
            Expect(await Reply(), 226, L.T("download of {0}", path));
        }
        catch (Exception) { Drop(); throw; }		// (a transfer left half way: its reply still to come)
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
