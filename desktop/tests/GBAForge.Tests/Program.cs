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

// ---- settings: the options a new game starts with come back as they were left
{
    var set = new Settings();
    set.RememberOptions(new GameOptions { Scale = ScaleMode.Stretch, Filter = FilterMode.Lcd, FrameBlend = false, Layout = ButtonLayout.Nintendo });
    var back = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(set))!.DefaultOptions();
    Check(back.Scale == ScaleMode.Stretch && back.Filter == FilterMode.Lcd && !back.FrameBlend && back.Layout == ButtonLayout.Nintendo, "settings: default options survive a save and load");
    Check(new Settings().DefaultOptions().Scale == ScaleMode.Fit && new Settings().DefaultOptions().FrameBlend, "settings: first run defaults are fit and frame blending");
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
    var steps = new List<string>();
    var o1 = await Ps3Sender.Send(fake, job, launcher, res.OutputPath, (w, f) => { if (steps.Count == 0 || steps[^1] != w) steps.Add(w); });
    var st1 = await State();
    var files1 = st1.GetProperty("files");
    Check(o1 == Ps3Sender.Outcome.Installed && st1.GetProperty("installs").EnumerateArray().Any(e => e.GetString() == "/dev_hdd0/packages/GBAF00003.pkg"),
        $"send: a new game is uploaded and installed by webMAN ({string.Join(" > ", steps)})");
    Check(!files1.TryGetProperty("/dev_hdd0/packages/GBAF00003.pkg", out _), "send: the uploaded PKG is removed after the install");
    // the game is there now, with a save: sending again updates it in place
    (await http.GetAsync($"http://{fake}/fake-seed-save/dev_hdd0/game/GBAF00003")).Dispose();
    var o2 = await Ps3Sender.Send(fake, job, launcher, res.OutputPath);
    var files2 = (await State()).GetProperty("files");
    string G(string f) => files2.TryGetProperty("/dev_hdd0/game/GBAF00003/" + f, out var v) ? v[1].GetString()! : "";
    Check(o2 == Ps3Sender.Outcome.Updated, "send: an installed game is updated, not reinstalled");
    Check(G("USRDIR/rom.gba") == Sha(File.ReadAllBytes(job.RomPath)) && G("PARAM.SFO").Length > 0 && G("ICON0.PNG").Length > 0 && G("USRDIR/LICENSES/mGBA-MPL-2.0.txt").Length > 0,
        "send: the update copies the game's files");
    var wantEboot = PkgBuilder.InstalledEboot(launcher.Eboot, res.ContentId);
    Check(G("USRDIR/EBOOT.BIN") == Sha(wantEboot), $"send: the EBOOT is the one a PKG install leaves, whole ({files2.GetProperty("/dev_hdd0/game/GBAF00003/USRDIR/EBOOT.BIN")[0]} bytes)");
    Check(G("USRDIR/saves/rom.sav") == Sha(Enumerable.Repeat((byte)0x42, 32768).ToArray()), "send: the game's save is left alone");
    try { await Ps3Sender.Test("127.0.0.2"); Check(false, "send: no PS3 is a clear error"); }
    catch (Ps3Exception e) { Check(e.Message.Contains("No FTP server"), "send: no PS3 is a clear error: " + e.Message); }
}

Console.WriteLine(fails == 0 ? "\nall passed" : $"\n{fails} FAILED");
return fails == 0 ? 0 : 1;

static string FirstDiff(byte[] a, byte[] b)
{
    int n = Math.Min(a.Length, b.Length);
    for (int i = 0; i < n; i++) if (a[i] != b[i]) return $", first difference at 0x{i:X}";
    return a.Length == b.Length ? "" : ", lengths differ";
}
