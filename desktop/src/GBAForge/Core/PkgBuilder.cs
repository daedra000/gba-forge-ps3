// PkgBuilder: a PS3 NPDRM package from a folder's worth of files, as PSL1GHT's pkg.py packs it
// (free licence, game exec), then finalized as geohot's package_finalize does (pseudo-retail:
// the data AES-128-CTR encrypted with the retail key, flag 0x80, SHA-1 trailer). The same PKGs
// as PS3 World's builds make, which install on HEN and CFW.
//
// Ported from: PSL1GHT tools/ps3py/pkg.py (MIT, PSL1GHT Development Team) and
// tools/geohot/package_finalize.c (GPLv3, geohot). tests/ checks it byte for byte against them.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace GBAForge.Core;

public sealed class PkgEntry
{
    public string Name = "";        // "USRDIR/EBOOT.BIN": relative, '/' between folders
    public byte[]? Data;             // null: a folder
    public bool IsDirectory => Data == null;
}

public static class PkgBuilder
{
    const uint TypeNpdrmSelf = 0x1, TypeRaw = 0x3, TypeDirectory = 0x4, OverwriteAllowed = 0x80000000;

    // the retail PKG key (geohot's oddkeys.h), public since 2011
    static readonly byte[] RetailPkgAesKey = { 0x2E, 0x7B, 0x71, 0xD7, 0xC9, 0xC9, 0xA1, 0x4E, 0xA3, 0x22, 0x1F, 0x18, 0x88, 0x28, 0xB8, 0xF8 };

    /// <summary>
    /// Lists a staging tree the way pkg.py walks it, made deterministic: in each folder its files,
    /// then its folders (each followed by its own contents), names in ordinal order.
    /// </summary>
    public static List<PkgEntry> FromTree(SortedDictionary<string, byte[]?> tree)
    {
        var list = new List<PkgEntry>();
        void Walk(string dir)
        {
            string prefix = dir.Length == 0 ? "" : dir + "/";
            var children = tree.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal) && k.Length > prefix.Length && !k[prefix.Length..].Contains('/'))
                                    .OrderBy(k => k, StringComparer.Ordinal).ToList();
            foreach (var k in children.Where(k => tree[k] != null)) list.Add(new PkgEntry { Name = k, Data = tree[k] });
            foreach (var k in children.Where(k => tree[k] == null)) { list.Add(new PkgEntry { Name = k }); Walk(k); }
        }
        Walk("");
        return list;
    }

    public sealed record Item(string Name, ulong Size, bool IsDirectory, bool IsSelf);

    /// <summary>A PKG's items as it lists them (the order a PS3 installs them in), read back from its encrypted
    /// item table: this app's PKGs (finalized or not). InvalidDataException if it isn't one.</summary>
    public static List<Item> Items(byte[] pkg)
    {
        if (pkg.Length < 0x140 || BinaryPrimitives.ReadUInt32BigEndian(pkg) != 0x7F504B47) throw new InvalidDataException("not a PKG");
        uint n = BinaryPrimitives.ReadUInt32BigEndian(pkg.AsSpan(0x14));
        ulong dataOff = BinaryPrimitives.ReadUInt64BigEndian(pkg.AsSpan(0x20)), dataSize = BinaryPrimitives.ReadUInt64BigEndian(pkg.AsSpan(0x28));
        if (dataOff > (ulong)pkg.Length || dataSize > (ulong)pkg.Length - dataOff || (ulong)n * 0x20 > dataSize) throw new InvalidDataException("a damaged PKG header");
        bool finalized = pkg[4] == 0x80;
        byte[] Plain(int len)
        {
            var o = new byte[len];
            var input = pkg.AsSpan((int)dataOff, len).ToArray();
            if (finalized) AesCtr(RetailPkgAesKey, pkg[0x70..0x80], input, o, null);
            else o = Crypt(KeyToContext(pkg[0x60..0x70], 0), input);
            return o;
        }
        var table = Plain((int)n * 0x20);
        ulong end = (ulong)n * 0x20;
        for (int i = 0; i < n; i++)
            end = Math.Max(end, BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(i * 0x20)) + (ulong)BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(i * 0x20 + 4)));
        if (end > dataSize) throw new InvalidDataException("a damaged PKG item table");
        var plain = Plain((int)end);
        var items = new List<Item>();
        for (int i = 0; i < n; i++)
        {
            var e = plain.AsSpan(i * 0x20, 0x20);
            int nameOff = (int)BinaryPrimitives.ReadUInt32BigEndian(e), nameLen = (int)BinaryPrimitives.ReadUInt32BigEndian(e[4..]);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(e[24..]) & 0xFF;
            items.Add(new Item(Encoding.UTF8.GetString(plain, nameOff, nameLen), BinaryPrimitives.ReadUInt64BigEndian(e[16..]), type == TypeDirectory, type == TypeNpdrmSelf));
        }
        return items;
    }

    /// <param name="progress">0..1 as the data is encrypted</param>
    public static byte[] Build(IReadOnlyList<PkgEntry> files, string contentId, bool finalize = true, Action<double>? progress = null)
    {
        if (contentId.Length != 36) throw new ArgumentException($"content ID \"{contentId}\" must be 36 characters");
        byte[] cid = Encoding.ASCII.GetBytes(contentId);

        // ---- the item table: sizes and offsets (relative to the data area)
        int n = files.Count;
        var names = files.Select(f => Encoding.UTF8.GetBytes(f.Name)).ToArray();
        var sizes = new ulong[n];
        var flags = new uint[n];
        for (int i = 0; i < n; i++)
        {
            var f = files[i];
            if (f.IsDirectory) { sizes[i] = 0; flags[i] = OverwriteAllowed | TypeDirectory; }
            else if (f.Name == "USRDIR/EBOOT.BIN")
            {
                ulong s = (ulong)f.Data!.Length;
                sizes[i] = s < 0x30 ? s : ((s - 0x30 + 63) & ~63UL) + 0x30;		// (no SELF is that short: not wrapped round)
                flags[i] = OverwriteAllowed | TypeNpdrmSelf;
            }
            else { sizes[i] = (ulong)f.Data!.Length; flags[i] = OverwriteAllowed | TypeRaw; }
        }
        ulong off = (ulong)(0x20 * n);
        var nameOff = new ulong[n];
        for (int i = 0; i < n; i++) { nameOff[i] = off; off += (ulong)((names[i].Length + 0x0F) & ~0x0F); }
        var fileOff = new ulong[n];
        for (int i = 0; i < n; i++) { fileOff[i] = off; off += (sizes[i] + 0x0F) & ~0x0FUL; }

        // ---- the data area, in the clear
        var data = new MemoryStream();
        for (int i = 0; i < n; i++)
        {
            var e = new byte[0x20];
            BinaryPrimitives.WriteUInt32BigEndian(e.AsSpan(0), (uint)nameOff[i]);
            BinaryPrimitives.WriteUInt32BigEndian(e.AsSpan(4), (uint)names[i].Length);
            BinaryPrimitives.WriteUInt64BigEndian(e.AsSpan(8), fileOff[i]);
            BinaryPrimitives.WriteUInt64BigEndian(e.AsSpan(16), sizes[i]);
            BinaryPrimitives.WriteUInt32BigEndian(e.AsSpan(24), flags[i]);
            data.Write(e);
        }
        for (int i = 0; i < n; i++)
        {
            data.Write(names[i]);
            data.Write(new byte[((names[i].Length + 0x0F) & ~0x0F) - names[i].Length]);
        }
        int fileDescLength = (int)data.Length;

        using var qa = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        for (int i = 0; i < n; i++)
        {
            var f = files[i];
            if (f.IsDirectory) continue;
            byte[] fd = f.Data!;
            qa.AppendData(fd);
            data.Write(SelfWithNpd(fd, cid));
            long pad = (long)((sizes[i] + 0x0F) & ~0x0FUL) - (long)SelfWrittenLength(fd);
            if (pad > 0) data.Write(new byte[pad]);
        }
        byte[] plain = data.ToArray();
        ulong dataSize = (ulong)plain.Length;

        // ---- the header (QA digest over the files, the header as it was before the IDs, the table)
        byte[] header = Header(n, dataSize, null, null, null);
        qa.AppendData(header);
        qa.AppendData(plain, 0, fileDescLength);
        byte[] qaDigest = qa.GetHashAndReset()[..16];

        byte[] licensee = Crypt(KeyToContext(qaDigest, ulong.MaxValue), new byte[16]);
        header = Header(n, dataSize, cid, qaDigest, licensee);
        byte[] headerSha = SHA1.HashData(header)[3..19];

        byte[] meta = MetaBlock(dataSize);
        byte[] metaSha = SHA1.HashData(meta)[3..19];
        byte[] metaPadEnc = Crypt(KeyToContext(metaSha, 0), new byte[0x30]);
        byte[] metaPadEnc2 = Crypt(KeyToContext(headerSha, 0), metaPadEnc);

        var pkg = new byte[0x140 + plain.Length + 0x60];
        header.CopyTo(pkg, 0);
        headerSha.CopyTo(pkg, 0x80);
        metaPadEnc2.CopyTo(pkg, 0x90);
        meta.CopyTo(pkg, 0xC0);
        metaSha.CopyTo(pkg, 0x100);
        metaPadEnc.CopyTo(pkg, 0x110);

        if (!finalize)
        {
            byte[] enc = Crypt(KeyToContext(qaDigest, 0), plain, progress);
            enc.CopyTo(pkg, 0x140);
            return pkg;
        }
        // package_finalize: the data AES-128-CTR (retail key, IV = the K licensee field), the
        // finalize flag, and a SHA-1 of everything but the last 0x20 bytes in those bytes
        AesCtr(RetailPkgAesKey, licensee, plain, pkg.AsSpan(0x140, plain.Length), progress);
        pkg[4] = 0x80;
        SHA1.HashData(pkg.AsSpan(0, pkg.Length - 0x20)).CopyTo(pkg, pkg.Length - 0x20);
        return pkg;
    }

    static byte[] Header(int count, ulong dataSize, byte[]? cid, byte[]? qa, byte[]? licensee)
    {
        var h = new byte[0x80];
        var s = h.AsSpan();
        BinaryPrimitives.WriteUInt32BigEndian(s[0x00..], 0x7F504B47);  // "\x7FPKG"
        BinaryPrimitives.WriteUInt32BigEndian(s[0x04..], 0x01);         // type (finalize sets 0x80 in byte 4)
        BinaryPrimitives.WriteUInt32BigEndian(s[0x08..], 0xC0);         // package info
        BinaryPrimitives.WriteUInt32BigEndian(s[0x0C..], 0x05);
        BinaryPrimitives.WriteUInt32BigEndian(s[0x10..], 0x80);         // header size
        BinaryPrimitives.WriteUInt32BigEndian(s[0x14..], (uint)count);
        BinaryPrimitives.WriteUInt64BigEndian(s[0x18..], dataSize + 0x1A0);
        BinaryPrimitives.WriteUInt64BigEndian(s[0x20..], 0x140);
        BinaryPrimitives.WriteUInt64BigEndian(s[0x28..], dataSize);
        cid?.CopyTo(h, 0x30);
        qa?.CopyTo(h, 0x60);
        licensee?.CopyTo(h, 0x70);
        return h;
    }

    static byte[] MetaBlock(ulong dataSize)
    {
        uint[] w = { 1, 4, 3, 2, 4, 5, 3, 4, 0xE, 4, 8 };   // drm free, game exec, normal package
        var m = new byte[0x40];
        for (int i = 0; i < w.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(i * 4), w[i]);
        // 0x2C secondary version, 0x2E unk: 0
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(0x30), (uint)dataSize);
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(0x34), 5);
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(0x38), 4);
        BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(0x3C), 0x1061);   // packaged by
        return m;
    }

    // ---- an NPDRM SELF gets its NPD block rewritten with this package's content ID (pkg.py)
    static (bool patch, int digestOff) FindNpd(byte[] fd)
    {
        if (fd.Length < 0x70 || !fd.AsSpan(0, 9).SequenceEqual(new byte[] { (byte)'S', (byte)'C', (byte)'E', 0, 0, 0, 0, 2, 0x80 }))
            return (false, 0);
        ulong appInfo = BinaryPrimitives.ReadUInt64BigEndian(fd.AsSpan(0x28));
        ulong digest = BinaryPrimitives.ReadUInt64BigEndian(fd.AsSpan(0x58));
        if (appInfo + 0x18 > (ulong)fd.Length) return (false, 0);
        uint appType = BinaryPrimitives.ReadUInt32BigEndian(fd.AsSpan((int)appInfo + 0x0C));
        bool found = false;
        long d = (long)digest;
        if (digest > (ulong)fd.Length) return (false, 0);
        while (!found)
        {
            if (d + 0x10 > fd.Length) return (false, 0);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(fd.AsSpan((int)d));
            uint size = BinaryPrimitives.ReadUInt32BigEndian(fd.AsSpan((int)d + 4));
            ulong isNext = BinaryPrimitives.ReadUInt64BigEndian(fd.AsSpan((int)d + 8));
            if (type == 3) found = true;
            else if (size == 0) return (false, 0);		// (a header of no size would be read again forever)
            else d += size;
            if (isNext != 1) break;
        }
        d += 0x10;
        if (appType == 8 && found && d + 0x80 <= fd.Length) return (true, (int)d);
        return (false, 0);
    }

    static long SelfWrittenLength(byte[] fd) => fd.Length;   // (the NPD block replaces 0x80 bytes with 0x80)

    /// <summary>EBOOT.BIN as a PKG installs it: its NPD block carrying this content ID (for copying a game's files straight to the console).</summary>
    public static byte[] InstalledEboot(byte[] eboot, string contentId) => SelfWithNpd(eboot, Encoding.ASCII.GetBytes(contentId));

    static byte[] SelfWithNpd(byte[] fd, byte[] cid)
    {
        var (patch, at) = FindNpd(fd);
        if (!patch) return fd;
        var o = (byte[])fd.Clone();
        var m = o.AsSpan(at, 0x80);
        m.Clear();
        BinaryPrimitives.WriteUInt32BigEndian(m[0..], 0x4E504400);   // "NPD\0"
        BinaryPrimitives.WriteUInt32BigEndian(m[4..], 1);
        BinaryPrimitives.WriteUInt32BigEndian(m[8..], 3);            // free
        BinaryPrimitives.WriteUInt32BigEndian(m[12..], 1);
        cid.CopyTo(m[16..]);
        byte[] sha = SHA1.HashData(fd);
        for (int i = 0; i < 16; i++)
        {
            byte fileSha = sha[i];
            byte notSha = (byte)~fileSha;
            m[0x40 + i] = fileSha;
            m[0x50 + i] = notSha;
            m[0x60 + i] = (byte)((i == 15 ? 1 : 0) ^ notSha ^ 0xAA);
        }
        return o;
    }

    // ---- pkg.py's SHA-1 keystream: a 0x40-byte context (key[0:8] twice, key[8:16] twice, zeros,
    // a 64-bit big-endian counter at 0x38), each 16 bytes XORed with SHA-1(context), counter + 1
    static byte[] KeyToContext(byte[] key, ulong counter)
    {
        var c = new byte[0x40];
        Array.Copy(key, 0, c, 0, 8);
        Array.Copy(key, 0, c, 8, 8);
        Array.Copy(key, 8, c, 16, 8);
        Array.Copy(key, 8, c, 24, 8);
        BinaryPrimitives.WriteUInt64BigEndian(c.AsSpan(0x38), counter);
        return c;
    }

    static byte[] Crypt(byte[] context, byte[] input, Action<double>? progress = null)
    {
        var o = new byte[input.Length];
        var hash = new byte[20];
        ulong counter = BinaryPrimitives.ReadUInt64BigEndian(context.AsSpan(0x38));
        for (int p = 0; p < input.Length; p += 16)
        {
            SHA1.HashData(context, hash);
            int k = Math.Min(16, input.Length - p);
            for (int i = 0; i < k; i++) o[p + i] = (byte)(input[p + i] ^ hash[i]);
            BinaryPrimitives.WriteUInt64BigEndian(context.AsSpan(0x38), ++counter);
            if (progress != null && (p & 0xFFFFF) == 0) progress((double)p / input.Length);
        }
        return o;
    }

    // ---- AES-128-CTR as OpenSSL's CRYPTO_ctr128_encrypt: the whole 128-bit IV a big-endian counter
    static void AesCtr(byte[] key, byte[] iv, byte[] input, Span<byte> output, Action<double>? progress)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        const int chunk = 1 << 20;
        var counters = new byte[chunk];
        var stream = new byte[chunk];
        var ctr = (byte[])iv.Clone();
        for (int p = 0; p < input.Length; p += chunk)
        {
            int len = Math.Min(chunk, input.Length - p);
            int blocks = (len + 15) / 16;
            for (int b = 0; b < blocks; b++)
            {
                ctr.CopyTo(counters, b * 16);
                for (int j = 15; j >= 0; j--) if (++ctr[j] != 0) break;
            }
            aes.EncryptEcb(counters.AsSpan(0, blocks * 16), stream.AsSpan(0, blocks * 16), PaddingMode.None);
            for (int i = 0; i < len; i++) output[p + i] = (byte)(input[p + i] ^ stream[i]);
            progress?.Invoke((double)(p + len) / input.Length);
        }
    }
}
