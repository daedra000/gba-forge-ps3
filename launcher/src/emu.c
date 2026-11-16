/*
emu.c: emu.h on mGBA's core (third_party/mgba, MPL-2.0).

The ROM, the BIOS and the battery save are all VFiles in memory: nothing here touches the
disk (no mmap, which PSL1GHT doesn't have). The save's VFile is a memory chunk wrapped so
its sync - mGBA calls it once a game's writes have settled - only raises a flag; the
caller copies the save out and writes it (atomically, off the emulation thread).
*/
#include <stdlib.h>
#include <string.h>
#include <stdarg.h>
#include <stdio.h>
#include <time.h>

#include <mgba/core/core.h>
#include <mgba/core/config.h>
#include <mgba/core/log.h>
#include <mgba/core/blip_buf.h>
#include <mgba/gba/core.h>
#include <mgba/internal/gba/gba.h>
#include <mgba/internal/gba/savedata.h>
#include <mgba/internal/gba/cart/gpio.h>
#include <mgba/gb/core.h>
#include <mgba/internal/gb/gb.h>
#include <mgba/internal/gb/io.h>
#include <mgba/internal/gb/overrides.h>
#include <mgba/internal/gb/video.h>
#include <mgba-util/crc32.h>
#include <mgba-util/vfs.h>

#include "emu.h"
#include "lang.h"

extern void plat_log(const char *fmt, ...) __attribute__((format(printf, 1, 2)));

static struct mCore *core;
static uint32_t *framebuf;
static uint8_t *rom_copy, *bios_copy;
static int bios_loaded;
static struct VFile *save_mem;		// the save's bytes
static volatile int save_dirty;

/*
==================
mGBA's log: warnings and errors into ours (a cap, so a chatty game can't fill the disk)
==================
*/
static int log_lines;

static void Core_Log(struct mLogger *logger, int category, enum mLogLevel level, const char *format, va_list args)
{
	(void)logger;
	if (!(level & (mLOG_FATAL | mLOG_ERROR | mLOG_WARN)))
		return;
	if (log_lines >= 200) return;
	if (++log_lines == 200) { plat_log("mgba: (more messages are not logged)"); return; }
	char line[256];
	vsnprintf(line, sizeof(line), format, args);
	plat_log("mgba %s [%s]: %s", level & mLOG_FATAL ? "FATAL" : level & mLOG_ERROR ? "error" : "warn",
		mLogCategoryName(category), line);
}

static struct mLogger logger = {.log = Core_Log};

/*
==================
The save's VFile: a memory chunk whose sync only says "write me"
==================
*/
struct SaveVF {
	struct VFile d;
	struct VFile *mem;
};

#define MEM(vf) (((struct SaveVF *)(vf))->mem)
static bool SV_Close(struct VFile *vf) { free(vf); return true; }		// (the chunk is ours: emu_shutdown)
static off_t SV_Seek(struct VFile *vf, off_t o, int w) { return MEM(vf)->seek(MEM(vf), o, w); }
static ssize_t SV_Read(struct VFile *vf, void *b, size_t n) { return MEM(vf)->read(MEM(vf), b, n); }
static ssize_t SV_Readline(struct VFile *vf, char *b, size_t n) { return MEM(vf)->readline(MEM(vf), b, n); }
static ssize_t SV_Write(struct VFile *vf, const void *b, size_t n) { return MEM(vf)->write(MEM(vf), b, n); }
static void *SV_Map(struct VFile *vf, size_t n, int f) { return MEM(vf)->map(MEM(vf), n, f); }
static void SV_Unmap(struct VFile *vf, void *m, size_t n) { MEM(vf)->unmap(MEM(vf), m, n); }
static void SV_Truncate(struct VFile *vf, size_t n) { MEM(vf)->truncate(MEM(vf), n); }
static ssize_t SV_Size(struct VFile *vf) { return MEM(vf)->size(MEM(vf)); }
static bool SV_Sync(struct VFile *vf, void *b, size_t n)
{
	(void)vf; (void)b; (void)n;
	save_dirty = 1;
	return true;
}

static struct VFile *Save_VF(struct VFile *mem)
{
	struct SaveVF *s = calloc(1, sizeof(*s));
	if (!s) return NULL;
	s->mem = mem;
	s->d.close = SV_Close; s->d.seek = SV_Seek; s->d.read = SV_Read; s->d.readline = SV_Readline;
	s->d.write = SV_Write; s->d.map = SV_Map; s->d.unmap = SV_Unmap; s->d.truncate = SV_Truncate;
	s->d.size = SV_Size; s->d.sync = SV_Sync;
	return &s->d;
}

/*
==================
Start and stop
==================
*/
// a start that failed part way: what it had made let go of (inited: core->init and its config done)
static int Init_Failed(int inited)
{
	if (core) {
		if (inited) {
			mCoreConfigDeinit(&core->config);
			core->deinit(core);		// (frees the core too)
		} else {
			free(core);
		}
		core = NULL;
	}
	if (save_mem) { save_mem->close(save_mem); save_mem = NULL; }		// (after the core: it had the save attached)
	free(framebuf); framebuf = NULL;
	free(rom_copy); rom_copy = NULL;
	free(bios_copy); bios_copy = NULL;
	return 0;
}

static int vid_w = EMU_W, vid_h = EMU_H;
static const char *system_name = "GBA";
static int is_gb;					// the core is mGBA's Game Boy one
static int dmg_set;					// emu_set_palette was called: kept after a state loads too
static uint32_t dmg_colours[12];		// background, first sprite palette, second (0xRRGGBB)
static int gbc_known;					// the Game Boy Color has its own colours for this game
static uint32_t gbc_colours[12];
static void Find_Gbc_Colours(void);
static int cart_save = 0, cart_rtc = 0;		// emu_cartridge's (config.h's SAVE_AUTO, RTC_AUTO: 0)
static void Cartridge_Apply(void);

int emu_rom_kind(const uint8_t *rom, size_t size)
{
	struct VFile *vf = rom ? VFileFromConstMemory(rom, size) : NULL;
	if (!vf) return EMU_NONE;
	enum mPlatform p = mCoreIsCompatible(vf);
	vf->close(vf);
	return p == mPLATFORM_GBA ? EMU_GBA : p == mPLATFORM_GB ? EMU_GB : EMU_NONE;
}

int emu_width(void) { return vid_w; }
int emu_height(void) { return vid_h; }
const char *emu_system(void) { return system_name; }

int emu_init(const uint8_t *rom, size_t rom_size, const uint8_t *bios, size_t bios_size,
	const uint8_t *save, size_t save_size, char *err, int errlen)
{
	mLogSetDefaultLogger(&logger);
	// (shorter than a GBA's header: not a game at all, whatever an allocation of it says)
	if (!rom || rom_size < 0xC0) { lang_error(err, errlen, N_("the ROM isn't a GBA, Game Boy or Game Boy Color game the emulator recognises")); return 0; }
	framebuf = calloc(EMU_STRIDE * EMU_H, sizeof(uint32_t));
	rom_copy = malloc(rom_size);
	if (!framebuf || !rom_copy) { lang_error(err, errlen, N_("out of memory for the ROM (%u bytes)"), (unsigned)rom_size); return Init_Failed(0); }
	memcpy(rom_copy, rom, rom_size);

	// the system from the ROM's header: a GBA, or a Game Boy / Game Boy Color
	int kind = emu_rom_kind(rom_copy, rom_size);
	if (kind == EMU_NONE) { lang_error(err, errlen, N_("the ROM isn't a GBA, Game Boy or Game Boy Color game the emulator recognises")); return Init_Failed(0); }
	if (kind == EMU_GB && bios) { plat_log("emu: a Game Boy game: gba_bios.bin isn't for it (ignored)"); bios = NULL; }
	system_name = kind == EMU_GBA ? "GBA" : rom_size > 0x143 && (rom_copy[0x143] & 0x80) ? "GBC" : "GB";
	is_gb = kind == EMU_GB;
	dmg_set = gbc_known = 0;
	cart_save = cart_rtc = 0;
	core = mCoreCreate(kind == EMU_GBA ? mPLATFORM_GBA : mPLATFORM_GB);
	if (!core || !core->init(core)) { lang_error(err, errlen, N_("the emulator core didn't start")); return Init_Failed(0); }
	mCoreInitConfig(core, NULL);
	struct mCoreOptions opts = {
		.useBios = bios != NULL,
		.skipBios = false,
		.volume = 0x100,
		.sampleRate = 48000,
	};
	mCoreConfigLoadDefaults(&core->config, &opts);
	// (a Super Game Boy game: its picture only, 160x144, not inside the SGB's 256x224 border)
	mCoreConfigSetDefaultIntValue(&core->config, "sgb.borders", 0);
	mCoreLoadConfig(core);

	core->setVideoBuffer(core, (color_t *)framebuf, EMU_STRIDE);
	core->setAudioBufferSize(core, 4096);

	struct VFile *rvf = VFileFromMemory(rom_copy, rom_size);
	if (!rvf || !core->isROM(rvf)) {
		lang_error(err, errlen, N_("the ROM isn't a game the %s emulator recognises"), system_name);
		if (rvf) rvf->close(rvf);
		return Init_Failed(1);
	}
	rvf->seek(rvf, 0, SEEK_SET);
	if (!core->loadROM(core, rvf)) { lang_error(err, errlen, N_("the emulator couldn't load the ROM")); return Init_Failed(1); }

	if (bios) {
		bios_copy = malloc(bios_size);
		if (bios_copy) {
			memcpy(bios_copy, bios, bios_size);
			struct VFile *bvf = VFileFromMemory(bios_copy, bios_size);
			bios_loaded = bvf && core->loadBIOS(core, bvf, 0);
			if (!bios_loaded) plat_log("emu: gba_bios.bin was refused: using the HLE BIOS");
		}
	}

	save_mem = VFileMemChunk(save, save ? save_size : 0);
	struct VFile *svf = save_mem ? Save_VF(save_mem) : NULL;
	if (!svf || !core->loadSave(core, svf)) plat_log("emu: WARNING: no battery save attached (saves won't be kept)");

	core->reset(core);
	// the picture's size (after the reset: a Game Boy's model is chosen then)
	unsigned w = EMU_W, h = EMU_H;
	core->desiredVideoDimensions(core, &w, &h);
	if (w == 0 || h == 0 || w > EMU_W || h > EMU_H) { lang_error(err, errlen, N_("the game's picture is %ux%u, more than %dx%d"), w, h, EMU_W, EMU_H); return Init_Failed(1); }
	vid_w = (int)w;
	vid_h = (int)h;
	Find_Gbc_Colours();
	emu_audio_rate(48000.0 * GBA_FPS / 60.0);		// (a Game Boy's frame rate is the GBA's: 4194304 / 70224 Hz)
	return 1;
}

void emu_shutdown(void)
{
	if (!core) return;
	core->unloadROM(core);
	mCoreConfigDeinit(&core->config);
	core->deinit(core);
	core = NULL;
	if (save_mem) { save_mem->close(save_mem); save_mem = NULL; }
	free(framebuf); framebuf = NULL;
	free(rom_copy); rom_copy = NULL;
	free(bios_copy); bios_copy = NULL;
}

const char *emu_bios_used(void) { return bios_loaded ? "gba_bios.bin" : "HLE"; }

void emu_game_title(char out[17])
{
	memset(out, 0, 17);
	if (core) core->getGameTitle(core, out);		// (a Game Boy's is 16 letters: the 17th is the end)
	out[16] = 0;
}

void emu_game_code(char out[16])
{
	memset(out, 0, 16);
	if (core) core->getGameCode(core, out);
	out[15] = 0;
}

/*
==================
An original Game Boy's four shades: the 12 entries mGBA keeps (background, then the two sprite
palettes), each 0xRRGGBB. They're looked up when the game writes BGP / OBP0 / OBP1, so those are
written again with what they hold now: the change shows at once
==================
*/
static struct GB *Gb(void) { return core && is_gb ? (struct GB *)core->board : NULL; }

int emu_palettes(void)
{
	struct GB *gb = Gb();
	return gb && gb->model < GB_MODEL_SGB;		// (a Super Game Boy or a Color game has its own colours)
}

int emu_super_game_boy(void)
{
	struct GB *gb = Gb();
	return gb && (gb->model & GB_MODEL_SGB) && gb->model < GB_MODEL_CGB;
}

static void Dmg_Refresh(void)
{
	struct GB *gb = Gb();
	if (!dmg_set || !emu_palettes()) return;
	for (unsigned i = 0; i < 12; i++) GBVideoSetPalette(&gb->video, i, dmg_colours[i] & 0xffffff);
	GBVideoWritePalette(&gb->video, GB_REG_BGP, gb->memory.io[GB_REG_BGP]);
	GBVideoWritePalette(&gb->video, GB_REG_OBP0, gb->memory.io[GB_REG_OBP0]);
	GBVideoWritePalette(&gb->video, GB_REG_OBP1, gb->memory.io[GB_REG_OBP1]);
}

void emu_set_palette(const uint32_t colours[4])
{
	for (int i = 0; i < 12; i++) dmg_colours[i] = colours[i & 3];
	dmg_set = 1;
	Dmg_Refresh();
}

/*
==================
The colours a Game Boy Color gives an original Game Boy game it knows (its start-up ROM's table, which
mGBA carries: about 150 games, looked up by a CRC32 of the cartridge header). A palette the table leaves
out is the one before it, as mGBA's GBOverrideApply has it (the sprites take the background's)
==================
*/
static void Find_Gbc_Colours(void)
{
	struct GB *gb = Gb();
	gbc_known = 0;
	if (!gb || !emu_palettes() || !gb->memory.rom) return;
	struct GBCartridgeOverride o;
	memset(&o, 0, sizeof(o));
	o.headerCrc32 = doCrc32(&gb->memory.rom[0x100], sizeof(struct GBCartridge));
	// (GB_COLORS_CGB alone: mGBA 0.10.5's Super Game Boy lookup reads its table with the other's length)
	if (!GBOverrideColorFind(&o, GB_COLORS_CGB)) return;
	static const uint32_t grey[4] = {0xf8f8f8, 0xa8a8a8, 0x505050, 0x000000};		// (mGBA's own, under any it leaves out)
	for (int i = 0; i < 12; i++) gbc_colours[i] = grey[i & 3];
	for (int i = 0; i < 12; i++) {
		if (!(o.gbColors[i] & 0xff000000)) continue;
		uint32_t c = o.gbColors[i] & 0xffffff;
		gbc_colours[i] = c;
		if (i < 8) gbc_colours[i + 4] = c;
		if (i < 4) gbc_colours[i + 8] = c;
	}
	gbc_known = 1;
}

int emu_gbc_colours(void) { return gbc_known; }

void emu_use_gbc_colours(void)
{
	if (!gbc_known) return;
	memcpy(dmg_colours, gbc_colours, sizeof(dmg_colours));
	dmg_set = 1;
	Dmg_Refresh();
}

/*
==================
Frames and sound
==================
*/
void emu_run_frame(uint32_t keys)
{
	core->setKeys(core, keys);
	core->runFrame(core);
}

const uint32_t *emu_frame(void) { return framebuf; }

// (a reset puts mGBA's own idea of the cartridge back: the player's choice again over it)
void emu_reset(void) { if (core) { core->reset(core); Cartridge_Apply(); Dmg_Refresh(); } }

/*
==================
A GBA cartridge's save chip and clock, as the player set them for the game in the Windows app
==================
*/
static struct GBA *Gba(void) { return core && !is_gb ? (struct GBA *)core->board : NULL; }

static void Cartridge_Apply(void)
{
	struct GBA *gba = Gba();
	if (!gba) return;
	// config.h's SAVE_* order -> mGBA's
	static const enum SavedataType types[] = {SAVEDATA_AUTODETECT, SAVEDATA_SRAM, SAVEDATA_EEPROM, SAVEDATA_EEPROM512, SAVEDATA_FLASH512, SAVEDATA_FLASH1M};
	if (cart_save > 0 && cart_save < (int)(sizeof(types) / sizeof(types[0]))) GBASavedataForceType(&gba->memory.savedata, types[cart_save]);
	if (cart_rtc == 1 && !(gba->memory.hw.devices & HW_RTC)) {
		GBAHardwareInitRTC(&gba->memory.hw);
		GBASavedataRTCRead(&gba->memory.savedata);		// (the clock's offset, kept after the save)
	} else if (cart_rtc == 2) {
		gba->memory.hw.devices &= ~HW_RTC;
	}
}

int emu_cartridge(int save_type, int rtc)
{
	if (!Gba()) return 0;
	cart_save = save_type;
	cart_rtc = rtc;
	Cartridge_Apply();
	return 1;
}

const char *emu_save_type(void)
{
	struct GBA *gba = Gba();
	if (!gba) return "";
	switch (gba->memory.savedata.type) {
	case SAVEDATA_SRAM: return "SRAM 32 KB";
	case SAVEDATA_SRAM512: return "SRAM 64 KB";
	case SAVEDATA_FLASH512: return "Flash 64 KB";
	case SAVEDATA_FLASH1M: return "Flash 128 KB";
	case SAVEDATA_EEPROM: return "EEPROM 8 KB";
	case SAVEDATA_EEPROM512: return "EEPROM 512 B";
	case SAVEDATA_FORCE_NONE: return "none";
	default: return "";		// (not known until the game first touches it)
	}
}

int emu_has_rtc(void) { struct GBA *gba = Gba(); return gba && (gba->memory.hw.devices & HW_RTC); }

static int64_t (*clock_fn)(void);
// (a Game Boy cartridge's clock keeps the time it was last read in the save, as other emulators do: UTC,
// so a save moved to or from a PC keeps its time; a GBA's makes a calendar date of it: local)
static time_t Clock_Now(struct mRTCSource *src) { (void)src; return clock_fn && !is_gb ? (time_t)clock_fn() : time(0); }
static struct mRTCSource clock_src = {.unixTime = Clock_Now};

void emu_set_clock(int64_t (*local_now)(void))
{
	clock_fn = local_now;
	if (!core) return;
	core->rtc.custom = &clock_src;
	core->rtc.override = RTC_CUSTOM_START;
}

void emu_audio_rate(double rate)
{
	blip_set_rates(core->getAudioChannel(core, 0), core->frequency(core), rate);
	blip_set_rates(core->getAudioChannel(core, 1), core->frequency(core), rate);
}

int emu_audio_read(int16_t *out, int max_frames)
{
	blip_t *l = core->getAudioChannel(core, 0), *r = core->getAudioChannel(core, 1);
	int n = blip_samples_avail(l);
	if (n > max_frames) n = max_frames;
	if (n <= 0) return 0;
	blip_read_samples(l, out, n, 1);
	blip_read_samples(r, out + 1, n, 1);
	return n;
}

void emu_audio_drop(void)
{
	blip_clear(core->getAudioChannel(core, 0));
	blip_clear(core->getAudioChannel(core, 1));
}

/*
==================
Battery save
==================
*/
int emu_save_pending(void)
{
	if (!save_dirty) return 0;
	save_dirty = 0;
	return 1;
}

uint8_t *emu_save_copy(size_t *len)
{
	*len = 0;
	if (!save_mem) return NULL;
	ssize_t n = save_mem->size(save_mem);
	if (n <= 0) return NULL;
	uint8_t *buf = malloc(n);
	if (!buf) return NULL;
	off_t pos = save_mem->seek(save_mem, 0, SEEK_CUR);
	save_mem->seek(save_mem, 0, SEEK_SET);
	ssize_t got = save_mem->read(save_mem, buf, n);
	save_mem->seek(save_mem, pos, SEEK_SET);
	if (got != n) { free(buf); return NULL; }
	*len = n;
	return buf;
}

/*
==================
Save states
==================
*/
size_t emu_state_size(void) { return core ? core->stateSize(core) : 0; }
int emu_state_save(void *buf) { return core && core->saveState(core, buf); }
// (a state holds the colours it was saved with, and a GBA cartridge's save chip and clock as they were
// then: the picked shades, and the save type and clock set for the game, again over them)
int emu_state_load(const void *buf)
{
	if (!core || !core->loadState(core, buf)) return 0;
	Cartridge_Apply();
	Dmg_Refresh();
	return 1;
}
