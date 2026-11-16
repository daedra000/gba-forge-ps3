// GBA Forge core tests. The golden folder (tests/make_golden.sh, made with the WSL tools) holds a
// package tree and what PSL1GHT's sfo.py, pkg.py and package_finalize made of it: ours must match
// byte for byte.
using System.Text;
using GBAForge.Core;

int fails = 0;
void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
    if (!ok) fails++;
}

if (args.Length < 1) { Console.WriteLine("usage: GBAForge.Tests <golden folder>"); return 2; }
string golden = args[0];
string Tree(string p) => Path.Combine(golden, "tree", p);

// ---- PARAM.SFO against sfo.py
string title = File.ReadAllText(Path.Combine(golden, "title.txt")).Trim();
string titleId = File.ReadAllText(Path.Combine(golden, "titleid.txt")).Trim();
string contentId = File.ReadAllText(Path.Combine(golden, "contentid.txt")).Trim();
byte[] sfo = Sfo.Build(title, titleId);
byte[] sfoWant = File.ReadAllBytes(Tree("PARAM.SFO"));
Check(sfo.AsSpan().SequenceEqual(sfoWant), $"PARAM.SFO matches sfo.py ({sfo.Length} / {sfoWant.Length} bytes)");

// ---- the package against pkg.py (debug) and package_finalize (retail)
var tree = new SortedDictionary<string, byte[]?>(StringComparer.Ordinal);
string root = Path.Combine(golden, "tree");
foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
    tree[Path.GetRelativePath(root, d).Replace('\\', '/')] = null;
foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
    tree[Path.GetRelativePath(root, f).Replace('\\', '/')] = File.ReadAllBytes(f);
var entries = PkgBuilder.FromTree(tree);
Console.WriteLine("     items: " + string.Join(", ", entries.Select(e => e.Name)));

byte[] debug = PkgBuilder.Build(entries, contentId, finalize: false);
byte[] debugWant = File.ReadAllBytes(Path.Combine(golden, "expected-debug.pkg"));
Check(debug.AsSpan().SequenceEqual(debugWant), $"debug PKG matches pkg.py ({debug.Length} / {debugWant.Length} bytes{FirstDiff(debug, debugWant)})");

byte[] retail = PkgBuilder.Build(entries, contentId, finalize: true);
byte[] retailWant = File.ReadAllBytes(Path.Combine(golden, "expected.pkg"));
Check(retail.AsSpan().SequenceEqual(retailWant), $"finalized PKG matches package_finalize ({retail.Length} / {retailWant.Length} bytes{FirstDiff(retail, retailWant)})");

// ---- the ROM header, IDs, the config
var rom = RomInfo.Load(Tree("USRDIR/rom.gba"));
Check(rom.InternalTitle == "GBAFORGETEST" && rom.GameCode == "ZGFT" && rom.ChecksumOk, $"ROM header: \"{rom.InternalTitle}\" {rom.GameCode}, checksum {(rom.ChecksumOk ? "OK" : "bad")}");
Check(rom.Crc32 == Convert.ToUInt32(File.ReadAllText(Path.Combine(golden, "romcrc.txt")).Trim(), 16), $"CRC32 {rom.Crc32:X8} matches zlib");
var hdr = new byte[0x200]; hdr[3] = 0xEA; hdr[0xB2] = 0x96; System.Text.Encoding.ASCII.GetBytes("THE URBZ AGB").CopyTo(hdr, 0xA0);
Check(RomInfo.Parse(hdr, "u.gba").SuggestedTitle() == "The Urbz", $"suggested title drops the trailing AGB (\"{RomInfo.Parse(hdr, "u.gba").SuggestedTitle()}\")");
Check(TitleIds.IsValid("GBAF04121") && !TitleIds.IsValid("GBA004121") && !TitleIds.IsValid("gbaf04121") && !TitleIds.IsValid("GBAF0412"), "title ID validation");
Check(TitleIds.Default(0x9A3F11C2) == $"GBAF{0x9A3F11C2u % 100000:D5}", "default title ID from the CRC");
Check(TitleIds.ContentId("GBAF04121", "axve") == "UP0001-GBAF04121_00-GBAFORGEAXVE0000" && TitleIds.ContentId("GBAF04121", "").Length == 36, "content IDs are 36 characters");
var rnd = TitleIds.Random(id => id != "GBAF00007", new Random(1));
Check(TitleIds.IsValid(rnd) && rnd.StartsWith("GBAF"), $"a random ID is valid ({rnd})");
{ var taken = new HashSet<string>(Enumerable.Range(0, 99990).Select(n => $"GBAF{n:D5}")); var r2 = TitleIds.Random(taken.Contains, new Random(2)); Check(!taken.Contains(r2) && TitleIds.IsValid(r2), $"a random ID skips taken ones ({r2})"); }
Check(TitleIds.NextFree("GBAF99999", id => id == "GBAF00000") == "GBAF00001", "the next free ID wraps and skips taken ones");
string ini = GameConfig.Write("Pocket #1; the best\nsecond line", "GBAF04121", 0x9A3F11C2, "AXVE", new GameOptions());
Check(ini.Contains("title = Pocket #1; the best second line\n") && ini.Contains("scale = fit\n") && ini.Contains("frame_blend = on\n") && ini.Contains("rom_crc32 = 9A3F11C2\n"), "gbaforge.ini: one-line title, fit by default");
{
    // the cartridge's save type and clock, and where the game was left: written for the launcher; defaults as before
    string d = GameConfig.Write("x", "GBAF00001", 1, "", new GameOptions());
    var po = new GameOptions { Save = SaveType.Flash1M, Rtc = RtcMode.On, Resume = ResumeMode.Always };
    string p = GameConfig.Write("x", "GBAF00001", 1, "", po);
    Check(d.Contains("save_type = auto\n") && d.Contains("rtc = auto\n") && d.Contains("resume = ask\n")
        && p.Contains("save_type = flash1m\n") && p.Contains("rtc = on\n") && p.Contains("resume = always\n"), "gbaforge.ini: save type, clock and resume ([emu])");
    var c2 = po.Copy();
    Check(c2.SameAs(po) && !new GameOptions().SameAs(po), "options: copied whole, compared whole (a changed save type rebuilds the PKG)");
    var st = new Settings();
    st.RememberOptions(po);
    var back = st.DefaultOptions();
    Check(back.Resume == ResumeMode.Always && back.Save == SaveType.Auto && back.Rtc == RtcMode.Auto, "options: resume is a new game's starting point; one game's save type and clock aren't");
}
Check(PackJob.OutputName("Pocket: Hero?", "GBAF00001") == "Pocket_ Hero_ [GBAF00001].pkg", "output names are valid Windows file names");
string longEmoji = new string('a', 79) + "\U0001F600" + "bbb";
Check(!PackJob.OutputName(longEmoji, "GBAF00001").Any(char.IsSurrogate) && PackJob.OutputName(longEmoji, "GBAF00001").StartsWith(new string('a', 79) + " ["),
    "output names: a long title cut short is never cut through an emoji");
var tooLong = new GameJob { Title = new string('é', 70), TitleId = "GBAF00001" };
Check(PackJob.Check(tooLong, null, 0).Any(p => p.Field == PackJob.Field.Title && p.Message.Contains("127 bytes")), "a title over 127 UTF-8 bytes is refused");

// ---- bad ROMs are refused with a reason
var bad = new byte[0x200];
try { RomInfo.Parse(bad, "zeros.gba"); Check(false, "a non-ROM is refused"); }
catch (RomException e) { Check(e.Message.Contains("bad ROM header"), "a non-ROM is refused: " + e.Message); }

// ---- homebrew or licensed, by the header; ROMs as mGBA takes them (what it won't run is refused here)
{
    byte[] Gba(string code, string maker, bool logo = true)
    {
        var d = new byte[0x8000];
        d[3] = 0xEA; d[0xB2] = 0x96;
        if (logo) for (int i = 4; i < 0xA0; i++) d[i] = (byte)(i * 7 + 1);		// (stand-in bytes where the logo goes)
        System.Text.Encoding.ASCII.GetBytes(code).CopyTo(d, 0xAC);
        System.Text.Encoding.ASCII.GetBytes(maker).CopyTo(d, 0xB0);
        return d;
    }
    var lic = RomInfo.Parse(Gba("BPEE", "01"), "a.gba");
    Check(!lic.Homebrew && !lic.Multiboot, "homebrew: a game code and a maker code: a licensed game's header");
    Check(RomInfo.Parse(Gba("0000", "01"), "b.gba").Homebrew && RomInfo.Parse(Gba("BPEE", "00"), "c.gba").Homebrew && RomInfo.Parse(Gba("", ""), "d.gba").Homebrew,
        "homebrew: no game code (blank or 0000), or maker 00: homebrew");
    Check(rom.Homebrew && rom.HomebrewWhy.Length > 0, $"homebrew: the test ROM (ours: maker 00) is homebrew ({rom.HomebrewWhy})");
    var blankHdr = RomInfo.Parse(Gba("", "", logo: false), "e.gba");
    Check(blankHdr.Homebrew && blankHdr.HomebrewWhy.Contains("logo"), "homebrew: a blank header (never through gbafix) is taken, as mGBA takes it: homebrew, for want of a logo");
    var noMagic = Gba("BPEE", "01"); noMagic[0xB2] = 0;
    var noBranch = Gba("BPEE", "01"); noBranch[3] = 0;
    int refused = 0;
    foreach (var d in new[] { noMagic, noBranch }) { try { RomInfo.Parse(d, "x.gba"); } catch (RomException) { refused++; } }
    Check(refused == 2, "ROMs: no entry branch, or a logo but no 0x96 at 0xB2, are refused (mGBA won't run them)");
    var bios = new byte[16384];
    for (int v = 0; v < 7; v++) { bios[4 * v] = 0x10; bios[4 * v + 3] = 0xEA; }
    bios[0xB2] = 0x96;
    try { RomInfo.Parse(bios, "gba_bios.bin.gba"); Check(false, "ROMs: a GBA BIOS isn't taken for a game"); }
    catch (RomException e) { Check(e.Message.Contains("BIOS"), "ROMs: a GBA BIOS isn't taken for a game: " + e.Message); }
    var notMb = RomInfo.Parse(Gba("BPEE", "01"), "demo.mb");
    Check(!notMb.Multiboot && notMb.Warnings.Any(w => w.Contains("multiboot")), "multiboot: a name ending .mb isn't enough (mGBA goes by what's in it): said so");
    // a branch of 24 at 0xC0 (as a cartridge's start-up code has), then an LDR from the pc of a RAM address: mGBA's scan finds it
    var mbScan = Gba("", "", logo: true);
    BitConverter.GetBytes(0xEA000006u).CopyTo(mbScan, 0xC0);		// B +24 (the offset field counts words)
    BitConverter.GetBytes(0xE59F0000u).CopyTo(mbScan, 0xC4);		// LDR r0, [pc, #0] -> the word at 0xCC
    BitConverter.GetBytes(0x02000100u).CopyTo(mbScan, 0xCC);
    var mbScanRom = RomInfo.Parse(mbScan, "demo.mb");
    Check(mbScanRom.Multiboot && mbScanRom.Homebrew && !mbScanRom.Warnings.Any(w => w.Contains("multiboot")), "multiboot: after a branch of 24, code loading a RAM address is one, as mGBA's scan sees it");
    var cartScan = (byte[])mbScan.Clone();
    BitConverter.GetBytes(0x08000100u).CopyTo(cartScan, 0xCC);
    BitConverter.GetBytes(0x08000200u).CopyTo(cartScan, 0xD0);
    Check(!RomInfo.Parse(cartScan, "demo.gba").Multiboot, "multiboot: code referring to the cartridge instead is a cartridge's");
    var mb = Gba("", "", logo: true); BitConverter.GetBytes(0xEA000000u | 0x40u).CopyTo(mb, 0xC0);
    Check(RomInfo.Parse(mb, "demo.gba").Multiboot, "homebrew: a small image with a forward branch at 0xC0 is a multiboot program, as mGBA sees it");
    byte[] Gb(byte old, string newLic = "")
    {
        var d = new byte[0x8000];
        new byte[] { 0xCE, 0xED, 0x66, 0x66 }.CopyTo(d, 0x104);
        d[0x14B] = old;
        System.Text.Encoding.ASCII.GetBytes(newLic).CopyTo(d, 0x144);
        return d;
    }
    Check(!RomInfo.Parse(Gb(0x01), "a.gb").Homebrew && !RomInfo.Parse(Gb(0x33, "08"), "b.gb").Homebrew, "homebrew: a Game Boy game naming its publisher is licensed");
    Check(RomInfo.Parse(Gb(0x00), "c.gb").Homebrew && RomInfo.Parse(Gb(0x33, "00"), "d.gb").Homebrew, "homebrew: a Game Boy ROM with no publisher is homebrew");
}

// ---- a phone photo: stored on its side with an EXIF note to turn it; used upright
{
    string photo = Path.Combine(golden, "photo.jpg");
    using (var b = new System.Drawing.Bitmap(200, 100))
    {
        using (var g = System.Drawing.Graphics.FromImage(b)) { g.Clear(System.Drawing.Color.Red); g.FillRectangle(System.Drawing.Brushes.Blue, 100, 0, 100, 100); }
        var pi = (System.Drawing.Imaging.PropertyItem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(System.Drawing.Imaging.PropertyItem));
        pi.Id = 0x0112; pi.Type = 3; pi.Len = 2; pi.Value = BitConverter.GetBytes((ushort)6);		// (6: turn it a quarter clockwise)
        b.SetPropertyItem(pi);
        b.Save(photo, System.Drawing.Imaging.ImageFormat.Jpeg);
    }
    using var turned = new System.Drawing.Bitmap(new MemoryStream(Art.FitImage(photo, Art.Icon0W, Art.Icon0H, new List<string>())));
    var top = turned.GetPixel(Art.Icon0W / 2, 20); var bottom = turned.GetPixel(Art.Icon0W / 2, Art.Icon0H - 20); var side = turned.GetPixel(20, Art.Icon0H / 2);
    Check(top.R > 200 && top.B < 80 && bottom.B > 200 && bottom.R < 80 && side.A == 0,
        $"art: a photo is turned as its EXIF note says (upright: red above blue, {top.Name}/{bottom.Name}), fitted with see-through sides");
}

// ---- titles: what can't be in one; what the PS3 has no letter for
Check(TitleText.Problem("Tab\there") != null && TitleText.Problem("Line\nbreak") != null && TitleText.Problem("zero\u200Bwidth") != null
    && TitleText.Problem("flip\u202Eit") != null && TitleText.Problem("half \uD83C") != null, "titles: tabs, line breaks, invisible and broken characters are refused");
Check(TitleText.Problem("Pokémon ★ Ruby: Ünïcödé #1; ok = fine") == null && TitleText.Problem("ポケモン 한국어 中文 繁體 Ελληνικά Русский العربية") == null,
    "titles: accents, symbols and every PS3 script are fine");
Check(TitleText.NotOnXmb("Hero 🎮 Quest ★") is [ "🎮" ] && TitleText.NotOnXmb("ポケモン 한국어 中文 Ελληνικά Русский العربية Ñandú ™ ♥").Count == 0
    && TitleText.NotOnXmb("ภาษาไทย").Count > 0, "titles: emoji and Thai aren't on the PS3 (no letter for them); Latin, Greek, Cyrillic, Arabic, CJK are");
Check(PackJob.Check(new GameJob { Title = "Tabbed\ttitle", TitleId = "GBAF00001" }, null, 0).Any(p => p.Field == PackJob.Field.Title), "titles: a tab stops the build");

// ---- the default art: right sizes, PNG
byte[] icon = Art.DefaultIcon0("Pocket Hero Adventure");
byte[] pic = Art.DefaultPic1("Pocket Hero Adventure");
using (var i = System.Drawing.Image.FromStream(new MemoryStream(icon))) Check(i.Width == 320 && i.Height == 176, "default ICON0 is 320x176");
using (var i = System.Drawing.Image.FromStream(new MemoryStream(pic))) Check(i.Width == 1920 && i.Height == 1080, "default PIC1 is 1920x1080");
Check(icon[0] == 0x89 && icon[1] == (byte)'P', "the art is PNG");
// a user's icon with transparency keeps it (padding included); a PIC1 is opaque
string tpng = Path.Combine(golden, "transparent-test.png");
using (var b = new System.Drawing.Bitmap(200, 200, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
{
    using (var g = System.Drawing.Graphics.FromImage(b)) { g.Clear(System.Drawing.Color.Transparent); g.FillEllipse(System.Drawing.Brushes.Red, 50, 50, 100, 100); }
    b.Save(tpng, System.Drawing.Imaging.ImageFormat.Png);
}
var tw = new List<string>();
using (var i = new System.Drawing.Bitmap(new MemoryStream(Art.FitImage(tpng, 320, 176, tw))))
    Check(i.GetPixel(0, 0).A == 0 && i.GetPixel(100, 88).A == 0 && i.GetPixel(160, 88).A == 255 && i.GetPixel(160, 88).R > 200,
        $"a transparent ICON0 stays transparent (corner a={i.GetPixel(0, 0).A}, inside the image a={i.GetPixel(100, 88).A}, centre {i.GetPixel(160, 88)})");
using (var i = new System.Drawing.Bitmap(new MemoryStream(Art.FitImage(tpng, 1920, 1080, tw))))
    Check(i.GetPixel(0, 0).A == 255, "PIC1 is opaque");
// a wide image for PIC1 is cropped to 16:9 (fills the screen: red to the very edges), not letterboxed
string wide = Path.Combine(golden, "wide-test.png");
using (var b = new System.Drawing.Bitmap(800, 200))
{
    using (var g = System.Drawing.Graphics.FromImage(b)) { g.Clear(System.Drawing.Color.Blue); g.FillRectangle(System.Drawing.Brushes.Red, 200, 0, 400, 200); }
    b.Save(wide, System.Drawing.Imaging.ImageFormat.Png);
}
using (var i = new System.Drawing.Bitmap(new MemoryStream(Art.FitImage(wide, 1920, 1080, tw))))
    Check(i.Width == 1920 && i.Height == 1080 && i.GetPixel(5, 5).R > 200 && i.GetPixel(1914, 1074).R > 200 && i.GetPixel(960, 2).R > 200,
        $"PIC1 covers 1920x1080, the overflow cropped (corners {i.GetPixel(5, 5)}, {i.GetPixel(1914, 1074)})");
Check(Art.Initials("Покемон") == "GB" && Art.Initials("ポケモン 金") == "GB" && Art.Initials("Pokémon 金 Gold") == "PG", $"initials of a title in another script are GB, not ?? ({Art.Initials("Покемон")}, {Art.Initials("Pokémon 金 Gold")})");
Check(Art.Initials("Pocket Hero Adventure") == "PH" && Art.Initials("The Urbz") == "UR" && Art.Initials("Pokémon Émeraude") == "PE" && Art.Initials("") == "GB",
    $"initials ({Art.Initials("Pocket Hero Adventure")}, {Art.Initials("The Urbz")}, {Art.Initials("Pokémon Émeraude")})");
foreach (var t in new[] { "The Urbz", "Golden Sun", "Metroid Fusion" })
{
    File.WriteAllBytes(Path.Combine(golden, $"sample-ICON0-{t.Replace(' ', '_')}.PNG"), Art.DefaultIcon0(t));
    File.WriteAllBytes(Path.Combine(golden, $"sample-PIC1-{t.Replace(' ', '_')}.PNG"), Art.DefaultPic1(t));
}
File.WriteAllBytes(Path.Combine(golden, "out-ICON0.PNG"), icon);
File.WriteAllBytes(Path.Combine(golden, "out-PIC1.PNG"), pic);

// ---- end to end: the app's own pack job, from the launcher folder and the ROM to a PKG
var launcher = LauncherBundle.Load(Path.Combine(golden, "launcher"));
Check(launcher.Licenses.ContainsKey("mGBA-MPL-2.0.txt"), $"launcher bundle {launcher.Version} loads, with its licences");
string outDir = Path.Combine(golden, "out");
if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
var job = new GameJob { RomPath = Tree("USRDIR/rom.gba"), Title = "GBA Forge app test", TitleId = "GBAF00003" };
var res = PackJob.Build(job, launcher, outDir, null);
byte[] made = File.ReadAllBytes(res.OutputPath);
Check(Path.GetFileName(res.OutputPath) == "GBA Forge app test [GBAF00003].pkg" && made[4] == 0x80 && made.Length == res.Size,
    $"PackJob made {Path.GetFileName(res.OutputPath)} ({made.Length} bytes, finalized, {res.ContentId})");
Check(!Directory.GetFiles(outDir, "*.part").Any(), "no half-written file left behind");
var madeTree = PackJob.MakeTree(job, launcher, null, new PackResult());
// ---- Game Boy and Game Boy Color: a tiny ROM of our own (no Nintendo data but the 4 logo bytes mGBA checks)
byte[] GbRom(bool color)
{
    var r = new byte[32768];
    r[0x101] = 0xC3; r[0x102] = 0x50; r[0x103] = 0x01;
    r[0x104] = 0xCE; r[0x105] = 0xED; r[0x106] = 0x66; r[0x107] = 0x66;
    System.Text.Encoding.ASCII.GetBytes("GBFORGETEST").CopyTo(r, 0x134);
    if (color) r[0x143] = 0x80;
    r[0x147] = 0x03; r[0x149] = 0x02;
    int x = 0; for (int i = 0x134; i <= 0x14C; i++) x = x - r[i] - 1;
    r[0x14D] = (byte)x;
    return r;
}
{
    var gbi = RomInfo.Parse(GbRom(false), "test.gb");
    Check(gbi.Platform == "GB" && gbi.RomFileName == "rom.gb" && gbi.ChecksumOk && gbi.InternalTitle == "GBFORGETEST" && gbi.Warnings.Count == 0,
        $"gb: a Game Boy ROM is read ({gbi.Platform}, \"{gbi.InternalTitle}\", checksum {(gbi.ChecksumOk ? "ok" : "wrong")}, {gbi.Warnings.Count} warnings)");
    var gbci = RomInfo.Parse(GbRom(true), "test.gbc");
    Check(gbci.Platform == "GBC" && gbci.RomFileName == "rom.gbc" && gbci.ChecksumOk, $"gb: a Game Boy Color ROM is read ({gbci.Platform})");
    try { RomInfo.Parse(new byte[32768], "zeros.gb"); Check(false, "gb: a .gb file that isn't one is refused"); }
    catch (RomException e) { Check(e.Message.Contains("zeros.gb"), "gb: a .gb file that isn't one is refused: " + e.Message); }
    var gba2 = RomInfo.Load(job.RomPath);
    Check(gba2.Platform == "GBA" && gba2.RomFileName == "rom.gba", "gb: a GBA ROM is still a GBA one");
    string gbPath = Path.Combine(golden, "test.gb");
    File.WriteAllBytes(gbPath, GbRom(false));
    var gbTree = PackJob.MakeTree(new GameJob { RomPath = gbPath, Title = "GB test", TitleId = "GBAF00077" }, launcher, null, new PackResult());
    string gbIni = System.Text.Encoding.UTF8.GetString(gbTree["USRDIR/gbaforge.ini"]!);
    Check(gbTree.ContainsKey("USRDIR/rom.gb") && !gbTree.ContainsKey("USRDIR/rom.gba") && gbIni.Contains("rom = rom.gb\n"),
        "gb: a Game Boy game is packed as USRDIR/rom.gb, named in gbaforge.ini");
}
Check(madeTree.ContainsKey("USRDIR/fonts/DejaVuSans.ttf") && madeTree.ContainsKey("USRDIR/fonts/DejaVuSans-Bold.ttf") && madeTree.ContainsKey("USRDIR/fonts/DejaVu.LICENSE")
    && madeTree.ContainsKey("USRDIR/LICENSES/NOTICE.txt") && madeTree.ContainsKey("USRDIR/EBOOT.BIN") && madeTree.ContainsKey("USRDIR/gbaforge.ini"),
    $"the game's files include the launcher's fonts and licences ({madeTree.Count} items)");
// the PKG's own list read back: the order a PS3 installs it in (a folder's files before its folders: the ROM isn't last)
{
    var want = PkgBuilder.FromTree(madeTree);
    var got = PkgBuilder.Items(made);
    Check(got.Select(i => i.Name).SequenceEqual(want.Select(i => i.Name)) && got.Where(i => !i.IsDirectory && !i.IsSelf).All(i => (int)i.Size == madeTree[i.Name]!.Length),
        $"the PKG's item list reads back, in order, sizes right (last: {got.Last(i => !i.IsDirectory).Name})");
    Check(got.Last(i => !i.IsDirectory).Name != "USRDIR/rom.gba" && got.FindIndex(i => i.Name == "USRDIR/rom.gba") < got.FindIndex(i => i.Name.StartsWith("USRDIR/fonts/")),
        "the PKG's last file isn't rom.gba: the launcher's licences and fonts install after it");
    Check(PkgBuilder.Items(debug).Select(i => i.Name).SequenceEqual(entries.Select(e => e.Name)), "the item list of an unfinalized PKG reads back too");
}
// an NPDRM SELF whose header chain has a header of size 0 (pointing at itself) isn't read forever
{
    var self = new byte[0x200];
    new byte[] { (byte)'S', (byte)'C', (byte)'E', 0, 0, 0, 0, 2, 0x80 }.CopyTo(self, 0);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(self.AsSpan(0x28), 0x70);		// app info
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(self.AsSpan(0x70 + 0x0C), 8);	// app type: NPDRM
    System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(self.AsSpan(0x58), 0x100);		// the headers
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(self.AsSpan(0x100), 1);		// type 1, size 0, another follows
    System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(self.AsSpan(0x108), 1);
    var npd = Task.Run(() => PkgBuilder.InstalledEboot(self, contentId));
    Check(npd.Wait(5000) && npd.Result.AsSpan().SequenceEqual(self), "a SELF with a header of size 0 is left as it is, not read forever");
}
// title IDs real games use are refused (a GBA game installed there would share their folder)
Check(TitleIds.IsReserved("BLUS30443") && TitleIds.IsReserved("BCES00001") && TitleIds.IsReserved("NPEB00001") && TitleIds.IsReserved("NPUA80001") && TitleIds.IsReserved("SLUS20946")
    && !TitleIds.IsReserved("GBAF00001") && !TitleIds.IsReserved("HBRW00001"), "title IDs: disc and PlayStation Store prefixes are Sony's");
Check(PackJob.Check(new GameJob { RomPath = job.RomPath, Title = "T", TitleId = "BLUS30443" }, null, 0).Any(p => p.Field == PackJob.Field.TitleId && p.Message.Contains("BLUS30443")),
    "a title ID like a real game's (BLUS30443) can't be built");
try { PackJob.Build(new GameJob { RomPath = job.RomPath, Title = "T", TitleId = "NPEB00001" }, launcher, outDir, null); Check(false, "building with a Store-style ID is refused"); }
catch (PackException e) { Check(e.Message.Contains("NPEB00001"), "building with a Store-style ID is refused: " + e.Message); }
// a cancelled build stops, leaving no .part
{
    using var cts = new CancellationTokenSource();
    try { PackJob.Build(job, launcher, Path.Combine(golden, "out-cancel"), null, (w, f) => { if (f > 0.5) cts.Cancel(); }, cts.Token); Check(false, "a cancelled build stops"); }
    catch (OperationCanceledException) { Check(!Directory.Exists(Path.Combine(golden, "out-cancel")) || !Directory.GetFiles(Path.Combine(golden, "out-cancel")).Any(), "a cancelled build stops, nothing left in the folder"); }
}
// a missing launcher is a clear error
try { LauncherBundle.Load(Path.Combine(golden, "no-launcher")); Check(false, "a missing launcher is refused"); }
catch (LauncherException e) { Check(e.Message.Contains("missing") && e.Message.Contains("GBAForgeForPS3.exe"), "a missing launcher is refused: " + e.Message); }

// XMB music: ATRAC3 / ATRAC3plus .at3 accepted, other audio refused with what it is
static byte[] Wav(ushort tag, int rate, byte[]? guid = null)
{
    int fmt = guid != null ? 40 : 20;
    var d = new byte[12 + 8 + fmt + 8 + 16];
    System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(d, 0);
    BitConverter.GetBytes(d.Length - 8).CopyTo(d, 4);
    System.Text.Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(d, 8);
    BitConverter.GetBytes(fmt).CopyTo(d, 16);
    BitConverter.GetBytes(tag).CopyTo(d, 20);
    BitConverter.GetBytes((ushort)2).CopyTo(d, 22);
    BitConverter.GetBytes(rate).CopyTo(d, 24);
    guid?.CopyTo(d, 20 + 24);
    System.Text.Encoding.ASCII.GetBytes("data").CopyTo(d, 20 + fmt);
    BitConverter.GetBytes(16).CopyTo(d, 24 + fmt);
    return d;
}
Check(Music.Describe(Wav(0x0270, 48000), out int mr) == "ATRAC3" && mr == 48000, "an ATRAC3 .at3 is recognised");
{
    var huge = Wav(0x0270, 48000);
    BitConverter.GetBytes(0x7FFFFFF8).CopyTo(huge, 16);		// (the fmt chunk's size: near 2 GB)
    string said = "";
    try { said = Music.Describe(huge, out _); } catch (Exception e) { said = e.GetType().Name; }
    Check(said == L.T("a WAV without a format"), $"music: a chunk size near 2 GB is a damaged file, not a crash ({said})");
}
Check(Music.Describe(Wav(0xFFFE, 48000, new byte[] { 0xBF, 0xAA, 0x23, 0xE9, 0x58, 0xCB, 0x71, 0x44, 0xA1, 0x19, 0xFF, 0xFA, 0x01, 0xE4, 0xCE, 0x62 }), out _) == "ATRAC3plus", "an ATRAC3plus .at3 is recognised");
string pcm = Path.Combine(golden, "pcm.wav"); File.WriteAllBytes(pcm, Wav(1, 44100));
try { Music.Load(pcm, new List<string>()); Check(false, "a PCM WAV is refused"); }
catch (MusicException e) { Check(e.Message.Contains("PCM WAV"), "a PCM WAV is refused: " + e.Message); }
string at3 = Path.Combine(golden, "music.at3"); File.WriteAllBytes(at3, Wav(0x0270, 44100));
var mw = new List<string>();
Check(Music.Load(at3, mw).Length > 0 && mw.Any(w => w.Contains("44100 Hz")), "a 44.1 kHz .at3 is used, with a warning");
var mjob = new GameJob { RomPath = Tree("USRDIR/rom.gba"), Title = "GBA Forge music test", TitleId = "GBAF00004", Snd0Path = at3 };
var mres = PackJob.Build(mjob, launcher, outDir, null);
mjob.Snd0Path = null;
var nres = PackJob.Build(mjob, launcher, Path.Combine(golden, "out-nomusic"), null);
Check(File.Exists(mres.OutputPath) && mres.Size > nres.Size, $"SND0.AT3 goes in the PKG ({mres.Size} with, {nres.Size} without)");

// ---- finding art online: the No-Intro catalogue read, a ROM matched, libretro's addresses, SteamGridDB's answers
{
    string dat = "clrmamepro (\n\tname \"Nintendo - Game Boy Advance\"\n)\n\n"
        + "game (\n\tname \"Pokemon - FireRed Version (USA, Europe) (Rev 1)\"\n\tserial \"BPRE\"\n\trom ( name \"x.gba\" size 16777216 crc 84EE4776 md5 00 sha1 00 serial \"BPRE\" )\n)\n"
        + "game (\n\tname \"Pokemon - FireRed Version (USA, Europe)\"\n\tserial \"BPRE\"\n\trom ( name \"y.gba\" size 16777216 crc DD88761C md5 00 sha1 00 serial \"BPRE\" )\n)\n"
        + "game (\n\tname \"Mario & Luigi - Superstar Saga (USA)\"\n\trom ( name \"z.gba\" size 8388608 crc 2E7B5A9B md5 00 sha1 00 )\n)\n";
    var games = ArtSearch.ParseDat(dat);
    Check(games.Count == 3 && games[0].Crc32 == 0x84EE4776 && games[0].Serial == "BPRE" && games[2].Serial == "", $"art: the catalogue is read ({games.Count} games)");
    var exact = ArtSearch.Match(games, 0x84EE4776, "", "anything");
    Check(exact.Count >= 1 && exact[0] == "Pokemon - FireRed Version (USA, Europe) (Rev 1)", "art: a ROM is found by its CRC32 first");
    var hack = ArtSearch.Match(games, 0x12345678, "BPRE", "Pokemon Memories");
    Check(hack.Count == 2 && hack.All(n => n.Contains("FireRed")), $"art: a ROM hack is found by the game code it kept ({hack.Count})");
    var words = ArtSearch.Match(games, 0, "", "mario luigi");
    Check(words.Count == 1 && words[0].StartsWith("Mario & Luigi"), "art: and any game by the words searched for");
    var noWords = ArtSearch.Match(games, 0x12345678, "", "");
    Check(noWords.Count == 0, "art: with no words (finding art for every game) only the ROM's own CRC32 or game code count, never a guess");
    Check(ArtSearch.ThumbFileName("Mario & Luigi: A/B?") == "Mario _ Luigi_ A_B_", "art: libretro's file names (&*/:`<>?\\| as _)");
    var lr = ArtSearch.Libretro("GBA", new[] { "Pokemon - FireRed Version (USA, Europe) (Rev 1)" }, forIcon: true);
    Check(lr.Count == 3 && lr[0].Kind == "Title screen" && lr[0].Url.Contains("Nintendo%20-%20Game%20Boy%20Advance/Named_Titles/") && lr[0].AltUrl != null && !lr[0].AltUrl!.Contains("Rev"),
        "art: libretro's title screen, box art and screenshot addresses, with the revision-less name to fall back on");
    var json = System.Text.Json.JsonDocument.Parse("{\"success\":true,\"data\":[{\"url\":\"https://x/a.png\",\"thumb\":\"https://x/a_t.jpg\"},{\"url\":\"https://x/b.png\",\"nsfw\":true},{\"url\":\"https://x/c.png\",\"humor\":true}]}").RootElement;
    var grid = ArtSearch.ParseGridItems(json, "Game", "Hero").ToList();
    Check(grid.Count == 1 && grid[0].ThumbUrl == "https://x/a_t.jpg" && grid[0].Url == "https://x/a.png", "art: SteamGridDB's answers read, nsfw and joke images left out");
    // SteamGridDB, a stand-in on this PC: an icon search gives logos, then wide grids; a background one, heroes;
    // a key it won't take is said plainly
    {
        int port = 18000 + Random.Shared.Next(1000);
        string prefix = $"http://localhost:{port}/api/v2/";
        var hl = new System.Net.HttpListener();
        hl.Prefixes.Add(prefix);
        hl.Start();
        var serve = Task.Run(async () =>
        {
            while (hl.IsListening)
            {
                System.Net.HttpListenerContext c;
                try { c = await hl.GetContextAsync(); } catch (Exception) { break; }
                string path = c.Request.Url!.AbsolutePath;
                if (c.Request.Headers["Authorization"] != "Bearer good") { c.Response.StatusCode = 401; c.Response.Close(); continue; }
                string body = path.Contains("/search/autocomplete/") ? "{\"success\":true,\"data\":[{\"id\":7,\"name\":\"Pocket Hero\"}]}"
                    : path.Contains("/logos/game/7") ? "{\"success\":true,\"data\":[{\"url\":\"https://x/logo.png\",\"thumb\":\"https://x/logo_t.png\"}]}"
                    : path.Contains("/grids/game/7") ? "{\"success\":true,\"data\":[{\"url\":\"https://x/grid.png\",\"thumb\":\"https://x/grid_t.jpg\"}]}"
                    : path.Contains("/heroes/game/7") ? "{\"success\":true,\"data\":[{\"url\":\"https://x/hero.png\",\"thumb\":\"https://x/hero_t.jpg\"}]}"
                    : "{\"success\":false,\"data\":[]}";
                var bytes = System.Text.Encoding.UTF8.GetBytes(body);
                c.Response.ContentType = "application/json";
                await c.Response.OutputStream.WriteAsync(bytes);
                c.Response.Close();
            }
        });
        string savedBase = ArtSearch.GridBase;
        ArtSearch.GridBase = prefix;
        try
        {
            var forIcon = await ArtSearch.SteamGrid("good", "pocket hero", forIcon: true);
            Check(forIcon.Count == 2 && forIcon[0].Kind == "Logo" && forIcon[0].Url == "https://x/logo.png" && forIcon[1].Kind == "Grid",
                $"art: SteamGridDB for an icon: logos first, then wide icons ({string.Join(", ", forIcon.Select(r => r.Kind))})");
            var forBg = await ArtSearch.SteamGrid("good", "pocket hero", forIcon: false);
            Check(forBg.Count == 1 && forBg[0].Kind == "Hero", "art: SteamGridDB for a background: heroes");
            try { await ArtSearch.SteamGrid("bad", "pocket hero", forIcon: true); Check(false, "art: SteamGridDB refusing the key is said"); }
            catch (ArtSearchException e) { Check(e.Message.Contains("SteamGridDB"), "art: SteamGridDB refusing the key is said: " + e.Message); }
        }
        finally { ArtSearch.GridBase = savedBase; hl.Stop(); }
    }
    // (GBAFORGE_ONLINE=1: the real thing, over the network)
    if (Environment.GetEnvironmentVariable("GBAFORGE_ONLINE") == "1")
    {
        var real = await ArtSearch.Dat("GBA");
        var names = ArtSearch.Match(real, 0x84EE4776, "BPRE", "Pokemon FireRed");
        Check(real.Count > 1000 && names.Any(n => n.Contains("FireRed")), $"art online: libretro's GBA catalogue ({real.Count} games), FireRed found: {string.Join(" | ", names.Take(3))}");
        var pics = ArtSearch.Libretro("GBA", names.Take(2), forIcon: false);
        string? got = null;
        // each kind's thumbnail as the search window fetches it: an image, or null for one libretro hasn't (never an error)
        var thumbs = new List<string>();
        foreach (var r in pics)
        {
            try { var d = await ArtSearch.Fetch(r.ThumbUrl); thumbs.Add(d == null ? "none" : d.Length.ToString()); }
            catch (Exception e) { thumbs.Add(e.GetType().Name + ": " + e.Message); }
        }
        Check(thumbs.Any(t => int.TryParse(t, out _)) && thumbs.All(t => t == "none" || int.TryParse(t, out _)), $"art online: libretro's thumbnails fetched ({string.Join(", ", thumbs)})");
        foreach (var r in pics) { try { got = await ArtSearch.Download(r); break; } catch (ArtSearchException) { } }
        Check(got != null && File.Exists(got) && new FileInfo(got).Length > 1000, $"art online: a picture downloaded into the art cache ({got})");
    }
}

// ---- settings: the options a new game starts with come back as they were left
{
    var set = new Settings();
    set.RememberOptions(new GameOptions { Scale = ScaleMode.Stretch, Filter = FilterMode.Lcd, FrameBlend = false, Layout = ButtonLayout.Nintendo });
    var back = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(set))!.DefaultOptions();
    Check(back.Scale == ScaleMode.Stretch && back.Filter == FilterMode.Lcd && !back.FrameBlend && back.Layout == ButtonLayout.Nintendo, "settings: default options survive a save and load");
    set.RememberOptions(new GameOptions { Filter = FilterMode.Crt });
    var crt = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(set))!.DefaultOptions();
    Check(crt.Filter == FilterMode.Crt && GameConfig.Write("T", "GBAF00001", 1, "", new GameOptions { Filter = FilterMode.Crt }, "rom.gba").Contains("filter = crt\n"),
        "settings: the CRT filter is remembered, and written as filter = crt");
    Check(new Settings().DefaultOptions().Scale == ScaleMode.Fit && new Settings().DefaultOptions().FrameBlend, "settings: first run defaults are fit and frame blending");
}

// ---- errors: damaged settings, expected vs unexpected failures, the log
{
    string sp = Settings.Path_();
    var good = new Settings { Ps3Address = "10.0.0.5" };
    Check(good.Save() && Settings.Load().Ps3Address == "10.0.0.5", "settings: written whole and read back");
    File.WriteAllText(sp, "{ \"Ps3Address\": \"10.0.0.");			// (cut off mid-write)
    var dmg = Settings.Load();
    Check(dmg.Ps3Address != "10.0.0.5" && dmg.DefaultOptions().Scale == ScaleMode.Fit && File.Exists(sp + ".bad"),
        "settings: a damaged settings.json gives the defaults, the old file kept as settings.json.bad");
    File.Delete(sp); File.Delete(sp + ".bad");
    Check(ErrorLog.Describe("test", new RomException("not a GBA ROM")) == "not a GBA ROM", "errors: an expected failure shows its own message");
    string un = ErrorLog.Describe("the error test", new InvalidOperationException("boom 4711"));
    Check(un.Contains("InvalidOperationException") && un.Contains("boom 4711") && un.Contains(ErrorLog.Path_())
        && File.ReadAllText(ErrorLog.Path_()).Contains("the error test") && File.ReadAllText(ErrorLog.Path_()).Contains("boom 4711"),
        "errors: an unexpected one is logged with where it happened, and the message says where the details are");
    Check(ErrorLog.Describe("t", new AggregateException(new Ps3Exception("no PS3"))) == "no PS3", "errors: a task's wrapped exception is unwrapped");
}

// ---- review fixes
{
    var j1 = new GameJob { RomPath = "a.gba", Title = "T", TitleId = "GBAF00001" };
    var c1 = j1.Copy();
    j1.Options.Scale = ScaleMode.Stretch;
    Check(!j1.SameAs(c1) && c1.Options.Scale == ScaleMode.Fit, "a build's copy of the job doesn't follow edits made while it builds; a changed option needs a rebuild");
    j1.Options.Scale = ScaleMode.Fit; j1.Icon0Path = "x.png";
    Check(!j1.SameAs(c1), "changed art needs a rebuild");
    string reg = Path.Combine(golden, "reg-test.json");
    File.WriteAllText(reg, "{ \"GBAF00001\": null, \"GBAF00002\": { \"Title\": \"A\", \"Crc32\": \"12345678\" } }");
    var rg = new TitleRegistry(reg);
    Check(rg.Has("GBAF00002") && !rg.Has("GBAF00001") && rg.TakenByOther("GBAF00002", 1) && !rg.TakenByOther("GBAF00001", 1), "the title registry skips null entries instead of crashing");
    File.Delete(reg);
    // two copies of the app, each with its own registry in memory: neither loses the other's builds
    var ra = new TitleRegistry(reg);
    var rb = new TitleRegistry(reg);
    ra.Record("GBAF00011", "A", 0x11111111);
    rb.Record("GBAF00022", "B", 0x22222222);
    var rboth = new TitleRegistry(reg);
    Check(rboth.Has("GBAF00011") && rboth.Has("GBAF00022") && rb.Has("GBAF00011"), "the title registry merges with what another copy of the app recorded since");
    // (hand-edited: an entry with no CRC - a missing property reads as "" - doesn't block its ID)
    File.WriteAllText(reg, "{ \"GBAF00033\": { \"Title\": \"Hand\" }, \"GBAF00044\": { \"Title\": \"X\", \"Crc32\": \"\" } }");
    var rh = new TitleRegistry(reg);
    Check(!rh.TakenByOther("GBAF00033", 0x12345678) && !rh.TakenByOther("GBAF00044", 0x12345678), "a registry entry with no CRC doesn't block its title ID");
    File.Delete(reg);
    // gbaforge.ini as the launcher reads it: a BOM, names in any case
    var ib = Ps3Sender.ReadIni(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("[GBAForge]\r\nFormat = 1\r\n[Game]\r\nTitle = X\r\nROM_CRC32 = 9a3f11c2\r\n")).ToArray());
    Check(ib.ours && ib.crc == "9A3F11C2" && ib.title == "X", $"a gbaforge.ini with a BOM and capitals is still GBA Forge's ({ib.ours}, {ib.crc})");
    Check(!Ps3Sender.ReadIni(Encoding.UTF8.GetBytes("[game]\nrom_crc32 = 9A3F11C2\n")).ours, "an ini without [gbaforge] isn't");
    try { Art.FitImage(Path.Combine(golden, "gone", "moved.png"), Art.Icon0W, Art.Icon0H, new List<string>()); Check(false, "a moved picture is an ArtException"); }
    catch (ArtException e) { Check(e.Message.Contains("moved.png"), "a picture that was moved or deleted is a clear art error, not a crash: " + e.Message); }
    L.Use("pt-BR");
    bool unknownIsEnglish = L.Current == "en" && !L.Rtl;
    // Automatic (and none) is Windows' language, picked as that code would be
    string sys = L.SystemLanguage();
    L.Use("auto"); string auto = L.Current;
    L.Use(null); string none = L.Current;
    L.Use(sys);
    Check(unknownIsEnglish && auto == L.Current && none == L.Current, $"an unknown language code falls back to English; Automatic is Windows' language ({sys}, used as {L.Current})");
    // each language loads (its file embedded, read by L itself) and translates
    var notLoaded = L.All.Where(l => l.Code != "en").Where(l => { L.Use(l.Code); return L.Current != l.Code || L.T("Settings") == "Settings" && L.T("Cancel") == "Cancel"; }).Select(l => l.Code).ToList();
    L.Use("ar");
    bool arRtl = L.Rtl;
    L.Use("en");
    Check(notLoaded.Count == 0 && arRtl && !L.Rtl, $"every language loads and translates, Arabic right to left{(notLoaded.Count > 0 ? ": not: " + string.Join(", ", notLoaded) : "")}");
}

// ---- the translations (lang/*.txt, from the staged src): every string the app shows is in en.txt, and
// every language has all of them, none dropped by L's check that a translation has the English's {0} {1}...
// (read from the files here: this assembly has Core, but the files are embedded in the app's)
{
    string? lang = null;
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        for (var d = new DirectoryInfo(start); d != null && lang == null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "GBAForge", "lang", "en.txt"))) lang = Path.Combine(d.FullName, "src", "GBAForge", "lang");
    if (lang == null) Console.WriteLine("skip the translations (no src/GBAForge/lang above here)");
    else
    {
        var holesRx = new System.Text.RegularExpressions.Regex(@"\{(\d+)(?:[,:][^}]*)?\}");		// (L's)
        string Holes(string t) => string.Join(",", holesRx.Matches(t).Select(m => m.Groups[1].Value).OrderBy(x => x));
        // "English<TAB>translation" lines, as L reads them (a "\n" left as written: the keys compare as they are)
        List<(string en, string tx)> Read(string code) => File.ReadAllLines(Path.Combine(lang, code + ".txt"), Encoding.UTF8)
            .Where(l => l.Length > 0 && l[0] != '#' && l.IndexOf('\t') > 0).Select(l => (l[..l.IndexOf('\t')], l[(l.IndexOf('\t') + 1)..])).ToList();
        var en = Read("en").Select(p => p.en).ToHashSet(StringComparer.Ordinal);
        var langBad = new List<string>();
        foreach (var lg in L.All.Where(l => l.Code != "en"))
        {
            if (!File.Exists(Path.Combine(lang, lg.Code + ".txt"))) { langBad.Add($"{lg.Code}: no file"); continue; }
            var lines = Read(lg.Code);
            var have = lines.Select(p => p.en).ToHashSet(StringComparer.Ordinal);
            var missing = en.Where(k => !have.Contains(k)).ToList();
            var dropped = lines.Where(p => p.tx.Length == 0 || Holes(p.en) != Holes(p.tx)).Select(p => p.en).ToList();
            // (a translation string.Format won't take: L.T shows the English for it)
            var unformattable = lines.Where(p => p.tx.Length > 0 && Holes(p.en) == Holes(p.tx) && !Formats(p.tx)).Select(p => p.en).ToList();
            if (missing.Count > 0) langBad.Add($"{lg.Code}: {missing.Count} missing (\"{missing[0]}\")");
            if (dropped.Count > 0) langBad.Add($"{lg.Code}: {dropped.Count} dropped for their {{0}}s (\"{dropped[0]}\")");
            if (unformattable.Count > 0) langBad.Add($"{lg.Code}: {unformattable.Count} that won't format (\"{unformattable[0]}\")");
        }
        Check(langBad.Count == 0, $"translations: all {L.All.Length - 1} languages have each of en.txt's {en.Count} strings, none left out" + (langBad.Count > 0 ? ": " + string.Join("; ", langBad) : ""));
        // every L.T("...") and L.N(n, "...", "...") in the source has its line in en.txt (found as tools/lang_keys.py finds them)
        const string lit = @"""((?:[^""\\]|\\.)*)""";
        var tRx = new System.Text.RegularExpressions.Regex(@"\bL\.T\(\s*" + lit);
        var nRx = new System.Text.RegularExpressions.Regex(@"\bL\.N\([^,]+,\s*" + lit + @"\s*,\s*" + lit);
        var srcDir = Path.GetDirectoryName(lang)!;
        var unlisted = new List<string>();
        int used = 0;
        foreach (var f in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(srcDir, f);
            if (rel.StartsWith("bin" + Path.DirectorySeparatorChar) || rel.StartsWith("obj" + Path.DirectorySeparatorChar)) continue;
            string text = string.Join("\n", File.ReadAllLines(f).Where(l => !l.TrimStart().StartsWith("//")));		// (comments aren't shown)
            var keys = tRx.Matches(text).Select(m => m.Groups[1].Value)
                .Concat(nRx.Matches(text).SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value }));
            foreach (var k0 in keys)
            {
                string k = k0.Replace("\\\"", "\"").Replace("\\\\", "\\");
                used++;
                if (!en.Contains(k) && !unlisted.Contains(k)) unlisted.Add(k);
            }
        }
        Check(used > 100 && unlisted.Count == 0, $"translations: the {used} L.T / L.N strings in the source all have their line in en.txt (tools/lang_keys.py)"
            + (unlisted.Count > 0 ? ": not there: " + string.Join(" | ", unlisted.Take(5)) : ""));
    }
}

// ---- Send to PS3, against tests/fake_webman.py (build.sh runs it and sets GBAFORGE_FAKE_PS3)
string? fake = Environment.GetEnvironmentVariable("GBAFORGE_FAKE_PS3");
if (fake == null) Console.WriteLine("skip Send to PS3 (no fake PS3)");
else
{
    using var http = new HttpClient();
    async Task<System.Text.Json.JsonElement> State() => System.Text.Json.JsonDocument.Parse(await http.GetStringAsync($"http://{fake}/fake-state")).RootElement;
    static string Sha(byte[] d) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(d)).ToLowerInvariant();
    Check(await Ps3Sender.Test(fake), "send: the PS3 answers over FTP");
    // what the fake installs: the game's files in the PKG's order (made here from the tree, not read from the PKG)
    async Task NextInstall(GameJob j)
    {
        var t = PackJob.MakeTree(j, launcher, null, new PackResult());
        var list = PkgBuilder.FromTree(t).Select(e => new object[] { e.Name, e.IsDirectory ? -1 : e.Data!.Length }).ToArray();
        string body = System.Text.Json.JsonSerializer.Serialize(new { crc = RomInfo.Load(j.RomPath).Crc32.ToString("X8"), files = list });
        (await http.PostAsync($"http://{fake}/fake-next-install", new StringContent(body))).Dispose();
    }
    await NextInstall(job);
    var steps = new List<string>();
    var o1 = await Ps3Sender.Send(fake, job, launcher, res.OutputPath, (w, f) => { if (steps.Count == 0 || steps[^1] != w) steps.Add(w); });
    var st1 = await State();
    var files1 = st1.GetProperty("files");
    Check(o1 == Ps3Sender.Outcome.Installed && st1.GetProperty("installs").EnumerateArray().Any(e => e.GetString() == "/dev_hdd0/packages/GBAF00003.pkg"),
        $"send: a new game is uploaded and installed by webMAN ({string.Join(" > ", steps)})");
    Check(!files1.TryGetProperty("/dev_hdd0/packages/GBAF00003.pkg", out _), "send: the uploaded PKG is removed after the install");
    var missing = PkgBuilder.FromTree(madeTree).Where(e => !e.IsDirectory && e.Name != "USRDIR/gbaforge.ini")
        .Where(e => !files1.TryGetProperty("/dev_hdd0/game/GBAF00003/" + e.Name, out var v) || v[0].GetInt64() != e.Data!.Length).Select(e => e.Name).ToList();
    Check(missing.Count == 0, $"send: Installed only once the PKG's last file is all there (the fonts after rom.gba too){(missing.Count > 0 ? ": missing " + string.Join(", ", missing) : "")}");
    // the game is there now, with a save: sending again updates it in place
    (await http.GetAsync($"http://{fake}/fake-seed-save/dev_hdd0/game/GBAF00003")).Dispose();
    // what an older version left that this one hasn't (music since taken off, a font a newer launcher dropped),
    // and what the player put there (a BIOS dump): the first go, the second stays
    using (var ftp = new Ps3Ftp(fake))
    {
        await ftp.Connect();
        await ftp.Upload("/dev_hdd0/game/GBAF00003/SND0.AT3", new byte[100]);
        await ftp.Upload("/dev_hdd0/game/GBAF00003/USRDIR/fonts/Dropped.ttf", new byte[100]);
        await ftp.Upload("/dev_hdd0/game/GBAF00003/USRDIR/gba_bios.bin", new byte[16384]);
    }
    var o2 = await Ps3Sender.Send(fake, job, launcher, res.OutputPath);
    var files2 = (await State()).GetProperty("files");
    string G(string f) => files2.TryGetProperty("/dev_hdd0/game/GBAF00003/" + f, out var v) ? v[1].GetString()! : "";
    Check(o2 == Ps3Sender.Outcome.Updated, "send: an installed game is updated, not reinstalled");
    Check(G("USRDIR/rom.gba") == Sha(File.ReadAllBytes(job.RomPath)) && G("PARAM.SFO").Length > 0 && G("ICON0.PNG").Length > 0 && G("USRDIR/LICENSES/mGBA-MPL-2.0.txt").Length > 0,
        "send: the update copies the game's files");
    var wantEboot = PkgBuilder.InstalledEboot(launcher.Eboot, res.ContentId);
    Check(G("USRDIR/EBOOT.BIN") == Sha(wantEboot), $"send: the EBOOT is the one a PKG install leaves, whole ({files2.GetProperty("/dev_hdd0/game/GBAF00003/USRDIR/EBOOT.BIN")[0]} bytes)");
    Check(G("USRDIR/saves/rom.sav") == Sha(Enumerable.Repeat((byte)0x42, 32768).ToArray()), "send: the game's save is left alone");
    Check(!files2.EnumerateObject().Any(f => f.Name.EndsWith(".gbaforge-new")), "send: the update leaves no temporary files");
    Check(G("SND0.AT3").Length == 0 && G("USRDIR/fonts/Dropped.ttf").Length == 0 && G("USRDIR/fonts/DejaVuSans.ttf").Length > 0,
        "send: an update deletes what the old version had and this one hasn't (the music taken off, a dropped font)");
    Check(G("USRDIR/gba_bios.bin").Length > 0, "send: and leaves what the player put there (a BIOS dump)");
    var renames = (await State()).GetProperty("renames").EnumerateArray().Select(r => r.GetString()!).ToList();
    Check(renames.Count > 1 && renames[^1] == "/dev_hdd0/game/GBAF00003/USRDIR/gbaforge.ini", $"send: gbaforge.ini is swapped in last ({renames.Count} renames, the last {renames.LastOrDefault()})");
    // a drop between deleting gbaforge.ini and renaming its new copy: still this game's folder, and sending again finishes it
    using (var ftp = new Ps3Ftp(fake))
    {
        await ftp.Connect();
        await ftp.Rename("/dev_hdd0/game/GBAF00003/USRDIR/gbaforge.ini", "/dev_hdd0/game/GBAF00003/USRDIR/gbaforge.ini.gbaforge-new");
    }
    try
    {
        int renamed = (await State()).GetProperty("renames").GetArrayLength();
        var o3 = await Ps3Sender.Send(fake, job, launcher, res.OutputPath);
        var st5 = await State();
        var f5 = st5.GetProperty("files");
        var r5 = st5.GetProperty("renames").EnumerateArray().Skip(renamed).Select(r => r.GetString()!).ToList();
        Check(r5.Count > 0 && r5[0] == "/dev_hdd0/game/GBAF00003/USRDIR/gbaforge.ini",
            $"send: an earlier cut-off swap's gbaforge.ini is put in place before anything is uploaded over its new copy (first rename {r5.FirstOrDefault()})");
        Check(o3 == Ps3Sender.Outcome.Updated && f5.TryGetProperty("/dev_hdd0/game/GBAF00003/USRDIR/gbaforge.ini", out _) && !f5.EnumerateObject().Any(f => f.Name.EndsWith(".gbaforge-new")),
            "send: an update cut off between gbaforge.ini's delete and rename is recognised and finished");
    }
    catch (Ps3Exception e) { Check(false, "send: an update cut off half way through swapping gbaforge.ini is recognised: " + e.Message); }
    // an ini written by hand: a BOM and capitals (the launcher reads it), still this game
    using (var ftp = new Ps3Ftp(fake))
    {
        await ftp.Connect();
        await ftp.Delete("/dev_hdd0/game/GBAF00003/USRDIR/gbaforge.ini");
        await ftp.Upload("/dev_hdd0/game/GBAF00003/USRDIR/gbaforge.ini", Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes($"[GBAFORGE]\r\nFORMAT = 1\r\n[GAME]\r\nROM_CRC32 = {res.Crc32:x8}\r\n")).ToArray());
    }
    try { Check(await Ps3Sender.Send(fake, job, launcher, res.OutputPath) == Ps3Sender.Outcome.Updated, "send: a gbaforge.ini with a BOM and capitals is still this game's"); }
    catch (Ps3Exception e) { Check(false, "send: a gbaforge.ini with a BOM and capitals is still this game's: " + e.Message); }
    // a transfer cut off part way (cancelled): the connection is opened again, not left a reply behind
    using (var ftp = new Ps3Ftp(fake))
    {
        await ftp.Connect();
        using var cts = new CancellationTokenSource();
        try { await ftp.Upload("/dev_hdd0/packages/cut.bin", new byte[16 * 1024 * 1024], f => { if (f > 0.1) cts.Cancel(); }, cts.Token); }
        catch (OperationCanceledException) { }
        Check(await ftp.DirectoryExists("/dev_hdd0/game") && await ftp.DirectoryExists("/dev_hdd0/packages") && !await ftp.DirectoryExists("/dev_hdd0/nothing"),
            "ftp: after a transfer cut off part way, the next commands get their own replies");
    }
    // never someone else's folder (another homebrew's, at an ID like ours)
    (await http.GetAsync($"http://{fake}/fake-seed-game/dev_hdd0/game/HBRW00001")).Dispose();
    var other = new GameJob { RomPath = job.RomPath, Title = "Clash", TitleId = "HBRW00001" };
    try { await Ps3Sender.Send(fake, other, launcher, res.OutputPath); Check(false, "send: another game's folder is refused"); }
    catch (Ps3Exception e)
    {
        var f3 = (await State()).GetProperty("files");
        Check(e.Message.Contains("HBRW00001") && f3.GetProperty("/dev_hdd0/game/HBRW00001/USRDIR/EBOOT.BIN")[0].GetInt32() == "someone else's game".Length && !f3.TryGetProperty("/dev_hdd0/game/HBRW00001/PARAM.SFO", out _),
            "send: a title ID used by a game not made by GBA Forge for PS3 is refused, its folder untouched: " + e.Message);
    }
    // nor a real game's ID: refused before anything is sent
    (await http.GetAsync($"http://{fake}/fake-seed-game/dev_hdd0/game/BLUS30443")).Dispose();
    try { await Ps3Sender.Send(fake, new GameJob { RomPath = job.RomPath, Title = "Clash", TitleId = "BLUS30443" }, launcher, res.OutputPath); Check(false, "send: a real game's title ID is refused"); }
    catch (Ps3Exception e) { Check(e.Message.Contains("BLUS30443") && !(await State()).GetProperty("files").TryGetProperty("/dev_hdd0/game/BLUS30443/PARAM.SFO", out _), "send: a real game's title ID is refused: " + e.Message); }
    // webMAN refusing the install is said at once, not after a 90 s wait
    (await http.GetAsync($"http://{fake}/fake-install-fails")).Dispose();
    var swFail = System.Diagnostics.Stopwatch.StartNew();
    try { await Ps3Sender.Send(fake, new GameJob { RomPath = job.RomPath, Title = "Refused", TitleId = "GBAF00006" }, launcher, res.OutputPath); Check(false, "send: webMAN refusing the install is an error"); }
    catch (Ps3Exception e) { Check(e.Message.Contains("404") && swFail.Elapsed.TotalSeconds < 30, $"send: webMAN refusing the install (404) is said at once ({swFail.Elapsed.TotalSeconds:0} s): " + e.Message); }
    string otherRom = Path.Combine(golden, "other.gba");
    var ob = File.ReadAllBytes(job.RomPath); ob[^1] ^= 0xFF; File.WriteAllBytes(otherRom, ob);
    try { await Ps3Sender.Send(fake, new GameJob { RomPath = otherRom, Title = "Other", TitleId = "GBAF00003" }, launcher, res.OutputPath); Check(false, "send: a different GBA game at the same ID is refused"); }
    catch (Ps3Exception e)
    {
        var f4 = (await State()).GetProperty("files");
        Check(f4.GetProperty("/dev_hdd0/game/GBAF00003/USRDIR/rom.gba")[1].GetString() == Sha(File.ReadAllBytes(job.RomPath)), "send: a different GBA game at the same title ID is refused, the installed one kept: " + e.Message);
    }
    // the games on the PS3: ours listed with its save (not another's folder, not a real game's); another's
    // never removed; ours removed with everything in it, and gone from the list
    var onPs3 = await Ps3Games.List(fake);
    Check(onPs3.Any(g => g.TitleId == "GBAF00003" && g.HasSave && g.Crc32.Length == 8) && onPs3.All(g => g.TitleId is not ("HBRW00001" or "BLUS30443")),
        $"ps3 games: ours listed, with its save; other folders not ({string.Join(", ", onPs3.Select(g => g.TitleId))})");
    // save backups: each game's saves copied off into a dated folder, one folder per game, exactly
    string bkRoot = Path.Combine(golden, "backups");
    var bk = await Ps3Games.BackUpSaves(fake, null, bkRoot);
    var savs = Directory.Exists(bk.Folder) ? Directory.GetFiles(bk.Folder, "rom.sav", SearchOption.AllDirectories) : Array.Empty<string>();
    Check(bk.Games >= 1 && savs.Any(p => Path.GetFileName(Path.GetDirectoryName(p)!).Contains("[GBAF00003]") && File.ReadAllBytes(p) is { Length: 32768 } d && d.All(x => x == 0x42)),
        $"backup: a game's saves come off the PS3 whole, in its own folder ({bk.Games} games, {bk.Files} files in {bk.Folder})");
    var none = await Ps3Games.BackUpSaves(fake, new[] { new InstalledGame("GBAF09999", "Nothing", "00000000", false) }, bkRoot);
    Check(none.Games == 0 && !Directory.Exists(none.Folder), "backup: a game with no saves leaves no empty folder behind");
    // restore: the backup's saves put back over what's on the PS3 now (the game played on meanwhile); the
    // backup's own note isn't sent; a game not on the PS3, or with another ROM there now, is left alone
    const string savPath = "/dev_hdd0/game/GBAF00003/USRDIR/saves/rom.sav";
    using (var w = new Ps3Ftp(fake)) { await w.Connect(); await w.Upload(savPath, Enumerable.Repeat((byte)0x77, 32768).ToArray()); }
    string gameBk = Directory.GetDirectories(bk.Folder).First(d => d.EndsWith("[GBAF00003]"));
    Check(File.Exists(Path.Combine(gameBk, Ps3Games.BackupInfo)) && File.ReadAllText(Path.Combine(gameBk, Ps3Games.BackupInfo)).Contains("crc32="),
        "backup: each game's folder says which ROM its saves are from");
    const string autoPath = "/dev_hdd0/game/GBAF00003/USRDIR/saves/auto.ss";
    using (var w = new Ps3Ftp(fake)) { await w.Connect(); await w.Upload(autoPath, new byte[64]); }
    var rs = await Ps3Games.RestoreSaves(fake, bk.Folder, onPs3);
    var fr = (await State()).GetProperty("files");
    Check(!fr.TryGetProperty(autoPath, out _), "restore: where the game was left since (newer than the backup's saves) goes, so it can't take the game past them");
    Check(rs.Games == 1 && fr.GetProperty(savPath)[1].GetString() == Sha(Enumerable.Repeat((byte)0x42, 32768).ToArray())
        && !fr.EnumerateObject().Any(f => f.Name.EndsWith(".gbaforge-new") || f.Name.EndsWith(Ps3Games.BackupInfo)),
        $"restore: the backup's saves are back on the PS3, nothing else left there ({rs.Games} games, {rs.Files} files)");
    string strange = Path.Combine(bkRoot, "elsewhere", "Pocket Hero [GBAF00003]");
    Directory.CreateDirectory(strange);
    File.WriteAllBytes(Path.Combine(strange, "rom.sav"), Enumerable.Repeat((byte)0x99, 32768).ToArray());
    File.WriteAllText(Path.Combine(strange, Ps3Games.BackupInfo), "title_id=GBAF00003\ncrc32=DEADBEEF\n");
    string notThere = Path.Combine(bkRoot, "elsewhere", "Not Installed [GBAF07777]");
    Directory.CreateDirectory(notThere);
    File.WriteAllBytes(Path.Combine(notThere, "rom.sav"), new byte[8192]);
    var rs2 = await Ps3Games.RestoreSaves(fake, Path.GetDirectoryName(strange)!, onPs3);
    Check(rs2.Games == 0 && rs2.Skipped.Count == 2 && (await State()).GetProperty("files").GetProperty(savPath)[1].GetString() == Sha(Enumerable.Repeat((byte)0x42, 32768).ToArray()),
        $"restore: another ROM's saves at that title ID, or a game not on the PS3, are skipped ({string.Join(", ", rs2.Skipped)})");
    File.Delete(Path.Combine(strange, Ps3Games.BackupInfo));
    var rs3 = await Ps3Games.RestoreSaves(fake, strange, onPs3);
    Check(rs3.Games == 1 && (await State()).GetProperty("files").GetProperty(savPath)[1].GetString() == Sha(Enumerable.Repeat((byte)0x99, 32768).ToArray()),
        "restore: one game's folder picked on its own (an older backup, without a note) goes back by its title ID");
    try { await Ps3Games.Remove(fake, "HBRW00001"); Check(false, "ps3 games: another game's folder isn't removed"); }
    catch (Ps3Exception e) { Check((await State()).GetProperty("files").TryGetProperty("/dev_hdd0/game/HBRW00001/USRDIR/EBOOT.BIN", out _), "ps3 games: another game's folder isn't removed: " + e.Message); }
    try { await Ps3Games.Remove(fake, "GBAF00003", "DEADBEEF"); Check(false, "ps3 games: a game that isn't the one listed isn't removed"); }
    catch (Ps3Exception e) { Check((await State()).GetProperty("files").TryGetProperty("/dev_hdd0/game/GBAF00003/USRDIR/EBOOT.BIN", out _), "ps3 games: a game that isn't the one listed (another ROM there now) isn't removed: " + e.Message); }
    await Ps3Games.Remove(fake, "GBAF00003", onPs3.First(g => g.TitleId == "GBAF00003").Crc32);
    var afterRemove = await State();
    bool gone = !afterRemove.GetProperty("dirs").EnumerateArray().Any(d => d.GetString()!.StartsWith("/dev_hdd0/game/GBAF00003"))
        && !afterRemove.GetProperty("files").EnumerateObject().Any(f => f.Name.StartsWith("/dev_hdd0/game/GBAF00003/"));
    Check(gone && afterRemove.GetProperty("dirs").EnumerateArray().Any(d => d.GetString() == "/dev_hdd0/game"), "ps3 games: removing one deletes its folder, saves and all (and nothing above it)");
    Check((await Ps3Games.List(fake)).All(g => g.TitleId != "GBAF00003"), "ps3 games: and it's no longer listed");
    try { await Ps3Sender.Test("127.0.0.2"); Check(false, "send: no PS3 is a clear error"); }
    catch (Ps3Exception e) { Check(e.Message.Contains("No FTP server"), "send: no PS3 is a clear error: " + e.Message); }
}

// ---- stress (GBAFORGE_STRESS=1): hostile and huge input
if (Environment.GetEnvironmentVariable("GBAFORGE_STRESS") == "1")
{
    var srnd = new Random(7);
    string sdir = Path.Combine(golden, "stress");
    if (Directory.Exists(sdir)) Directory.Delete(sdir, true);
    Directory.CreateDirectory(sdir);

    // ROMs: random bytes, random sizes: a RomException or a RomInfo, nothing else
    int romOther = 0, romOk = 0;
    for (int i = 0; i < 400; i++)
    {
        int size = i % 4 == 0 ? srnd.Next(0, 300) : srnd.Next(0, 200000);
        var b = new byte[size];
        srnd.NextBytes(b);
        if (i % 3 == 0 && size > 0xC0) { b[3] = 0xEA; b[0xB2] = 0x96; }
        string f = Path.Combine(sdir, $"r{i}.gba");
        File.WriteAllBytes(f, b);
        try { RomInfo.Load(f).SuggestedTitle(); romOk++; }
        catch (RomException) { }
        catch (Exception e) { romOther++; Console.WriteLine($"     srom {i} ({size} B): {e.GetType().Name}: {e.Message}"); }
    }
    Check(romOther == 0, $"stress: 400 random ROM files, only RomInfo or RomException ({romOk} read as ROMs)");

    // titles: every awkward kind, through Check, the SFO, the ini and the file name
    string srom = Tree("USRDIR/rom.gba");
    var titles = new[] { "ポケット ヒーロー アドベンチャー", "مغامرة البطل", "Hero 🎮 Quest", new string('a', 127), new string('é', 63) + "a", new string('é', 64),
        "Line\nbreak", "Hash # semi ; equals = ", "Bad <>:\"/\\|?* name", "CON", "trailing dots...", "   spaces   ", "\t\ttabs", "" };
    int titleOther = 0;
    foreach (var t in titles)
    {
        var j = new GameJob { RomPath = srom, Title = t, TitleId = "GBAF00777" };
        var probs = PackJob.Check(j, null, 0);
        try
        {
            if (probs.Count == 0)
            {
                byte[] sfoBytes = Sfo.Build(t.Trim().Replace("\r", " ").Replace("\n", " "), "GBAF00777");
                string sini = GameConfig.Write(t, "GBAF00777", 1, "ABCD", new GameOptions());
                string name = PackJob.OutputName(t.Trim(), "GBAF00777");
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || sini.Split('\n').Count(l => l.StartsWith("title = ")) != 1) titleOther++;
                if (sfoBytes.Length == 0) titleOther++;
                var r2 = PackJob.Build(j, launcher, sdir, null);
                if (!File.Exists(r2.OutputPath)) titleOther++;
            }
        }
        catch (Exception e) { titleOther++; Console.WriteLine($"     title {t[..Math.Min(12, t.Length)]}: {e.GetType().Name}: {e.Message}"); }
    }
    Check(titleOther == 0, $"stress: {titles.Length} awkward titles: checked, written, packed, valid file names");
    Check(PackJob.Check(new GameJob { RomPath = srom, Title = new string('é', 64), TitleId = "GBAF00777" }, null, 0).Count == 1, "stress: 128 bytes of title is refused, 127 is fine");

    // art: huge, tiny, broken, not an image, extreme shapes
    var artFiles = new List<(string path, bool ok)>();
    void Img(string name, int w, int h)
    {
        using var b = new System.Drawing.Bitmap(w, h);
        using (var g = System.Drawing.Graphics.FromImage(b)) g.Clear(System.Drawing.Color.Teal);
        string f = Path.Combine(sdir, name);
        b.Save(f, System.Drawing.Imaging.ImageFormat.Png);
        artFiles.Add((f, true));
    }
    Img("huge.png", 8000, 8000); Img("tiny.png", 1, 1); Img("wide.png", 4000, 20); Img("tall.png", 20, 4000);
    string broken = Path.Combine(sdir, "broken.png"); var bb = new byte[5000]; srnd.NextBytes(bb); bb[0] = 0x89; bb[1] = (byte)'P'; File.WriteAllBytes(broken, bb); artFiles.Add((broken, false));
    string text = Path.Combine(sdir, "notes.png"); File.WriteAllText(text, "not an image"); artFiles.Add((text, false));
    int artBad = 0;
    foreach (var (f, ok) in artFiles)
        foreach (var (w, h) in new[] { (Art.Icon0W, Art.Icon0H), (Art.Pic1W, Art.Pic1H) })
        {
            try
            {
                var bytes = Art.FitImage(f, w, h, new List<string>());
                using var im = System.Drawing.Image.FromStream(new MemoryStream(bytes));
                if (!ok || im.Width != w || im.Height != h) artBad++;
            }
            catch (ArtException) { if (ok) artBad++; }
            catch (Exception e) { artBad++; Console.WriteLine($"     art {Path.GetFileName(f)}: {e.GetType().Name}: {e.Message}"); }
        }
    Check(artBad == 0, "stress: art 8000x8000, 1x1, 4000x20, 20x4000 fitted; a broken PNG and a text file refused with ArtException");
    {
        // over 64 megapixels: refused before it's decoded (said plainly), not run out of memory on
        string huge = Path.Combine(sdir, "too-big.png");
        using (var b = new System.Drawing.Bitmap(8001, 8001)) b.Save(huge, System.Drawing.Imaging.ImageFormat.Png);
        var mem = GC.GetTotalMemory(true);
        try { Art.FitImage(huge, Art.Pic1W, Art.Pic1H, new List<string>()); Check(false, "stress: a picture over 64 megapixels is refused"); }
        catch (ArtException e) { Check(e.NotAnImage && e.Message.Contains("8001x8001"), "stress: a picture over 64 megapixels is refused: " + e.Message); }
        // how long the art takes (each runs off the window's thread; the list's thumbnails two at a time)
        string photo = Path.Combine(sdir, "photo-1080.jpg");
        using (var b = new System.Drawing.Bitmap(1920, 1080))
        {
            using (var g = System.Drawing.Graphics.FromImage(b)) for (int y = 0; y < 1080; y += 8) g.FillRectangle(new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(y % 256, (y * 3) % 256, 200)), 0, y, 1920, 8);
            b.Save(photo, System.Drawing.Imaging.ImageFormat.Jpeg);
        }
        double Ms(Action a, int n = 5) { a(); var sw = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < n; i++) a(); return sw.Elapsed.TotalMilliseconds / n; }
        double iconMs = Ms(() => Art.FitImage(photo, Art.Icon0W, Art.Icon0H, new List<string>()));
        double picMs = Ms(() => Art.FitImage(photo, Art.Pic1W, Art.Pic1H, new List<string>()));
        double bigPic = Ms(() => Art.FitImage(Path.Combine(sdir, "huge.png"), Art.Pic1W, Art.Pic1H, new List<string>()), 2);
        double defIcon = Ms(() => Art.DefaultIcon0("Pocket Hero Adventure"));
        double defPic = Ms(() => Art.DefaultPic1("Pocket Hero Adventure"));
        var sw100 = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) Art.DefaultIcon0("Game " + i);
        double hundred = sw100.Elapsed.TotalMilliseconds;
        Console.WriteLine($"     art timings: icon {iconMs:0} ms, background {picMs:0} ms (from 1920x1080), background from 8000x8000 {bigPic:0} ms, built-in icon {defIcon:0} ms, built-in background {defPic:0} ms, 100 built-in icons {hundred:0} ms");
        Check(picMs < 1500 && defPic < 1500 && bigPic < 5000, $"stress: art renders in time (a background {picMs:0} ms, built-in {defPic:0} ms, from 8000x8000 {bigPic:0} ms)");
    }
    foreach (var t in new[] { "", "a", "ポケット", "مغامرة", new string('W', 300), "🎮🎮🎮", "The Urbz", "A B C D E F G H I J K L M N O P" })
    {
        try { Art.DefaultIcon0(t); Art.DefaultPic1(t); }
        catch (Exception e) { artBad++; Console.WriteLine($"     default art {t[..Math.Min(8, t.Length)]}: {e.Message}"); }
    }
    Check(artBad == 0, "stress: default art for empty, CJK, Arabic, emoji and 300-character titles");

    // a PKG of 2,000 files (PSL1GHT's C pkg tool drops past 1,024)
    var big = new SortedDictionary<string, byte[]?>(StringComparer.Ordinal) { ["USRDIR"] = null, ["USRDIR/many"] = null };
    for (int i = 0; i < 2000; i++) big[$"USRDIR/many/f{i:D4}.bin"] = new byte[srnd.Next(1, 300)];
    var bigEntries = PkgBuilder.FromTree(big);
    var bigPkg = PkgBuilder.Build(bigEntries, "UP0001-GBAF00888_00-GBAFORGEXXXX0000");
    uint items = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bigPkg.AsSpan(0x14));
    Check(items == 2002 && bigPkg[4] == 0x80, $"stress: a PKG of 2,000 files lists them all ({items} items)");

    // a 32 MB ROM, built (timed) and sent whole
    string bigRom = Path.Combine(sdir, "big.gba");
    var romBytes = new byte[32 * 1024 * 1024];
    srnd.NextBytes(romBytes);
    File.ReadAllBytes(srom).CopyTo(romBytes, 0);
    File.WriteAllBytes(bigRom, romBytes);
    var bigJob = new GameJob { RomPath = bigRom, Title = "Big game", TitleId = "GBAF00999" };
    var sw32 = System.Diagnostics.Stopwatch.StartNew();
    var bigRes = PackJob.Build(bigJob, launcher, sdir, null);
    Check(bigRes.Size > 32 * 1024 * 1024, $"stress: a 32 MB ROM packs in {sw32.Elapsed.TotalSeconds:0.0} s ({bigRes.Size / 1048576.0:0.0} MB)");
    if (fake != null)
    {
        using var http2 = new HttpClient();
        sw32.Restart();
        {
            var t = PackJob.MakeTree(bigJob, launcher, null, new PackResult());
            var list = PkgBuilder.FromTree(t).Select(e => new object[] { e.Name, e.IsDirectory ? -1 : e.Data!.Length }).ToArray();
            (await http2.PostAsync($"http://{fake}/fake-next-install", new StringContent(System.Text.Json.JsonSerializer.Serialize(new { crc = Crc32.Compute(romBytes).ToString("X8"), files = list })))).Dispose();
        }
        var o = await Ps3Sender.Send(fake, bigJob, launcher, bigRes.OutputPath);
        (await http2.GetAsync($"http://{fake}/fake-seed-save/dev_hdd0/game/GBAF00999")).Dispose();
        var o2 = await Ps3Sender.Send(fake, bigJob, launcher, bigRes.OutputPath);
        var st = System.Text.Json.JsonDocument.Parse(await http2.GetStringAsync($"http://{fake}/fake-state")).RootElement.GetProperty("files");
        string got = st.TryGetProperty("/dev_hdd0/game/GBAF00999/USRDIR/rom.gba", out var v) ? v[1].GetString()! : "";
        Check(o == Ps3Sender.Outcome.Installed && o2 == Ps3Sender.Outcome.Updated && got == Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(romBytes)).ToLowerInvariant(),
            $"stress: a 32 MB game installed, then updated over FTP, the ROM whole on the PS3 ({sw32.Elapsed.TotalSeconds:0.0} s)");
    }

    // title IDs: nearly all taken
    var taken = new HashSet<string>(Enumerable.Range(0, 100000).Where(n => n != 31337).Select(n => $"GBAF{n:D5}"));
    Check(TitleIds.Random(taken.Contains, new Random(3)) == "GBAF31337" && TitleIds.NextFree("GBAF00000", taken.Contains) == "GBAF31337", "stress: the one free ID of 100,000 is found");
    try { TitleIds.NextFree("GBAF00000", _ => true); Check(false, "stress: no free ID is an error"); }
    catch (InvalidOperationException) { Check(true, "stress: no free ID left is an error, not a hang"); }
}

Console.WriteLine(fails == 0 ? "\nall passed" : $"\n{fails} FAILED");
return fails == 0 ? 0 : 1;

// a translation string.Format takes (its braces right; the values take any {0:X2}, {1:0.0}...)
static bool Formats(string t)
{
    try { string.Format(System.Globalization.CultureInfo.InvariantCulture, t, Enumerable.Repeat((object)new AnyFormat(), 10).ToArray()); return true; }
    catch (FormatException) { return false; }
}

static string FirstDiff(byte[] a, byte[] b)
{
    int n = Math.Min(a.Length, b.Length);
    for (int i = 0; i < n; i++) if (a[i] != b[i]) return $", first difference at 0x{i:X}";
    return a.Length == b.Length ? "" : ", lengths differ";
}

sealed class AnyFormat : IFormattable { public string ToString(string? format, IFormatProvider? p) => "x"; }
