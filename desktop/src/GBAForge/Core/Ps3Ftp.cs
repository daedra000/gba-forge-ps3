// A small FTP client for a PS3 running webMAN MOD (its FTP server on port 21 takes any login):
// enough to upload files, make folders and see what's there. No packages (FtpWebRequest is
// obsolete): a TcpClient, passive mode, binary.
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

    public Ps3Ftp(string host) { this.host = host; }

    public async Task Connect(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeoutMs);
        try { await control.ConnectAsync(host, 21, cts.Token); }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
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

    async Task<(int code, string text)> Reply()
    {
        try { return await ReplyCore(); }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            throw new Ps3Exception(L.T("The PS3 closed the FTP connection ({0}). Try again; if it keeps happening, restart webMAN MOD or the PS3.", e.Message.TrimEnd('.')));
        }
    }

    async Task<(int code, string text)> ReplyCore()
    {
        string? line = await reader!.ReadLineAsync();
        if (line == null || line.Length < 3 || !int.TryParse(line[..3], out int code)) throw new Ps3Exception(L.T("The PS3's FTP server closed the connection."));
        var all = new StringBuilder(line);
        if (line.Length > 3 && line[3] == '-')		// a multi-line reply ends with "123 "
            while ((line = await reader.ReadLineAsync()) != null)
            {
                all.Append('\n').Append(line);
                if (line.Length >= 4 && line.StartsWith(code.ToString()) && line[3] == ' ') break;
            }
        return (code, all.ToString());
    }

    async Task<(int code, string text)> Command(string cmd)
    {
        byte[] b = Encoding.UTF8.GetBytes(cmd + "\r\n");
        try { await stream!.WriteAsync(b); }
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
        return r.code == 213 && long.TryParse(r.text[4..].Trim(), out long n) ? n : -1;
    }

    public async Task Delete(string path) => await Command($"DELE {path}");

    async Task<TcpClient> Passive()
    {
        var r = await Command("PASV");
        Expect(r, 227, "passive mode");
        int a = r.text.IndexOf('('), z = r.text.IndexOf(')', a + 1);
        var n = r.text[(a + 1)..z].Split(',').Select(int.Parse).ToArray();
        var data = new TcpClient();
        // (the address the PS3 names is its own: use the one we reached it on, in case of NAT)
        try { await data.ConnectAsync(host, n[4] * 256 + n[5]); }
        catch (SocketException e) { data.Dispose(); throw new Ps3Exception(L.T("The PS3 didn't accept the data connection ({0}).", e.Message)); }
        return data;
    }

    /// <summary>Uploads data to an absolute path, reporting 0..1.</summary>
    public async Task Upload(string path, byte[] data, Action<double>? progress = null, CancellationToken ct = default)
    {
        using var conn = await Passive();
        var r = await Command($"STOR {path}");
        if (r.code != 150 && r.code != 125) throw new Ps3Exception(L.T("The PS3 refused to receive {0}: {1}", path, r.text));
        try { await SendData(conn, data, progress, ct); }
        catch (Exception e) when (e is IOException or SocketException)
        {
            throw new Ps3Exception(L.T("Sending {0} to the PS3 was cut off ({1}).", path, e.Message.TrimEnd('.')));
        }
        Expect(await Reply(), 226, $"upload of {path}");
    }

    static async Task SendData(TcpClient conn, byte[] data, Action<double>? progress, CancellationToken ct)
    {
        var ds = conn.GetStream();
        const int chunk = 256 * 1024;
        for (int p = 0; p < data.Length; p += chunk)
        {
            ct.ThrowIfCancellationRequested();
            int n = Math.Min(chunk, data.Length - p);
            await ds.WriteAsync(data.AsMemory(p, n), ct);
            progress?.Invoke((double)(p + n) / data.Length);
        }
        await ds.FlushAsync(ct);
        // a graceful end: "no more data", then wait for the server to close its side. Closing at
        // once could drop the last bytes still in flight (a cut-short file: found by the tests)
        conn.Client.Shutdown(SocketShutdown.Send);
        conn.ReceiveTimeout = TimeoutMs;
        var sink = new byte[256];
        try { while (await ds.ReadAsync(sink, ct) > 0) { } } catch (IOException) { }
        ds.Dispose();
        conn.Close();
    }

    public void Dispose()
    {
        try { if (stream != null) stream.Write(Encoding.ASCII.GetBytes("QUIT\r\n")); } catch (Exception) { }
        control.Dispose();
    }
}

public sealed class Ps3Exception : Exception
{
    public Ps3Exception(string message) : base(message) { }
}
