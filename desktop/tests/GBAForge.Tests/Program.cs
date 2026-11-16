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
Check(TitleIds.NextFree("GBAF99999", id => id == "GBAF00000") == "GBAF00001", "the next free ID wraps and skips taken ones");
string ini = GameConfig.Write("Pocket #1; the best\nsecond line", "GBAF04121", 0x9A3F11C2, "AXVE", new GameOptions());
Check(ini.Contains("title = Pocket #1; the best second line\n") && ini.Contains("scale = fit\n") && ini.Contains("frame_blend = on\n") && ini.Contains("rom_crc32 = 9A3F11C2\n"), "gbaforge.ini: one-line title, fit by default");
Check(PackJob.OutputName("Pocket: Hero?", "GBAF00001") == "Pocket_ Hero_ [GBAF00001].pkg", "output names are valid Windows file names");
var tooLong = new GameJob { Title = new string('é', 70), TitleId = "GBAF00001" };
Check(PackJob.Check(tooLong, null, 0).Any(p => p.Contains("127 bytes")), "a title over 127 UTF-8 bytes is refused");

// ---- bad ROMs are refused with a reason
var bad = new byte[0x200];
try { RomInfo.Parse(bad, "zeros.gba"); Check(false, "a non-ROM is refused"); }
catch (RomException e) { Check(e.Message.Contains("bad ROM header"), "a non-ROM is refused: " + e.Message); }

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
// a missing launcher is a clear error
try { LauncherBundle.Load(Path.Combine(golden, "no-launcher")); Check(false, "a missing launcher is refused"); }
catch (LauncherException e) { Check(e.Message.Contains("missing") && e.Message.Contains("GBAForgeForPS3.exe"), "a missing launcher is refused: " + e.Message); }

Console.WriteLine(fails == 0 ? "\nall passed" : $"\n{fails} FAILED");
return fails == 0 ? 0 : 1;

static string FirstDiff(byte[] a, byte[] b)
{
    int n = Math.Min(a.Length, b.Length);
    for (int i = 0; i < n; i++) if (a[i] != b[i]) return $", first difference at 0x{i:X}";
    return a.Length == b.Length ? "" : ", lengths differ";
}
