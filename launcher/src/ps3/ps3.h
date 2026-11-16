#ifndef PS3_H
#define PS3_H

#include <stdint.h>
#include "../version.h"
#include "../overlay.h"

// sys_ps3.c
void ps3_log_open(const char *usrdir);
void ps3_log_close(void);

// video_ps3.c
int video_init(const char *usrdir);
void video_set_mode(int scale, int filter);		// config.h's SCALE_* / FILTER_*
void video_set_game_size(int w, int h);			// the game's picture (emu_width x emu_height), once it's known
// src: emu_frame() (0x00BBGGRR, EMU_STRIDE); ov may be NULL. Waits for the last flip, then queues one
int video_frame(const uint32_t *src, overlay_t *ov);	// 0: not drawn (the system holds the display), the caller paces itself
int video_forced_flips(void);
void video_reflip(void);
int video_gpu(void);
int video_refresh_hz(void);		// the display's: 50 or 60
int video_width(void);
int video_height(void);
void video_shutdown(void);

// audio_ps3.c
int ps3_audio_init(void);
void ps3_audio_push(const int16_t *pcm, int frames);
void ps3_audio_mute(int on);			// fast-forward (underruns aren't counted)
int ps3_audio_fill(void);			// frames waiting to be played; -1 without sound
unsigned ps3_audio_underruns(void);
void ps3_audio_shutdown(void);

#endif
