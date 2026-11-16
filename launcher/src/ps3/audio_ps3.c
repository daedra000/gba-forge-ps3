/*
audio_ps3.c: the audio port (PSL1GHT libaudio). Port set-up and the feeding thread are
PS3 World's (Lumina's audio_ps3.c, from NZ:P PS3's snd_ps3.c): 2 channels, 8 blocks of
256 float frames at 48 kHz, a thread woken by the port's notify queue that fills the
block after the one being played - here from the ring the emulation writes into.
*/
#include <stdio.h>
#include <string.h>
#include <audio/audio.h>
#include <sys/thread.h>
#include <sys/event_queue.h>
#include <sysmodule/sysmodule.h>

#include "../plat.h"
#include "../ring.h"
#include "ps3.h"

#define BLOCK 256
#define CHANNELS 2

static ring_t ring;
static audioPortConfig port_config;
static u32 port_id;
static sys_event_queue_t port_queue;
static sys_ipc_key_t port_key;
static sys_ppu_thread_t feed_thread;
static volatile int feed_quit;
static int running;
static volatile u32 underruns;
static volatile int muted;		// fast-forward: no sound is sent, so an empty ring isn't an underrun

static void Audio_Thread(void *arg)
{
	static int16_t pcm[BLOCK * CHANNELS];
	volatile u64 *read_index = (volatile u64 *)(u64)port_config.readIndex;
	f32 *data_start = (f32 *)(u64)port_config.audioDataStart;
	u64 num_blocks = port_config.numBlocks;
	sys_event_t event;

	(void)arg;
	while (!feed_quit) {
		if (sysEventQueueReceive(port_queue, &event, 20 * 1000) != 0)
			continue;
		if (feed_quit)
			break;
		u32 wb = (u32)((*read_index + 1) % num_blocks);
		f32 *dst = data_start + wb * CHANNELS * BLOCK;
		int got = ring_read(&ring, pcm, BLOCK);
		if (got < BLOCK) {
			if ((got > 0 || ring.wr) && !muted) underruns++;		// (not before the first sound)
			memset(pcm + got * CHANNELS, 0, (BLOCK - got) * CHANNELS * sizeof(int16_t));
		}
		for (int i = 0; i < BLOCK * CHANNELS; i++)
			dst[i] = pcm[i] * (1.0f / 32768.0f);
	}
	sysThreadExit(0);
}

// a start-up that failed after the port's queue was set up: everything let go of again
static void Undo(int started)
{
	if (started) audioPortStop(port_id);
	audioRemoveNotifyEventQueue(port_key);
	sysEventQueueDestroy(port_queue, 0);
	audioPortClose(port_id);
	audioQuit();
}

int ps3_audio_init(void)
{
	audioPortParam params;
	s32 ret = sysModuleLoad(SYSMODULE_AUDIO);
	if (ret != 0 && ret != (s32)0x8001112E) {
		plat_log("audio: sysModuleLoad = 0x%08x", (unsigned)ret);
		return 0;
	}
	if (audioInit() != 0) {
		plat_log("audio: audioInit failed");
		return 0;
	}
	memset(&params, 0, sizeof(params));
	params.numChannels = AUDIO_PORT_2CH;
	params.numBlocks = AUDIO_BLOCK_8;
	params.attrib = AUDIO_PORT_INITLEVEL;
	params.level = 1.0f;
	if (audioPortOpen(&params, &port_id) != 0) {
		plat_log("audio: audioPortOpen failed");
		audioQuit();
		return 0;
	}
	if (audioGetPortConfig(port_id, &port_config) != 0 ||
		audioCreateNotifyEventQueue(&port_queue, &port_key) != 0) {
		plat_log("audio: port set-up failed");
		audioPortClose(port_id);
		audioQuit();
		return 0;
	}
	if (audioSetNotifyEventQueue(port_key) != 0) {
		plat_log("audio: audioSetNotifyEventQueue failed");
		Undo(0);		// (the queue too; removing one that was never set is refused, harmlessly)
		return 0;
	}
	sysEventQueueDrain(port_queue);
	if (audioPortStart(port_id) != 0) {
		plat_log("audio: audioPortStart failed");
		Undo(0);
		return 0;
	}
	feed_quit = 0;
	// priority 100 (above the main loop's 1000): a block is due every 5.3 ms
	ret = sysThreadCreate(&feed_thread, Audio_Thread, NULL, 100, 64 * 1024, THREAD_JOINABLE, (char *)"audio");
	if (ret != 0) {
		plat_log("audio: sysThreadCreate = 0x%08x", (unsigned)ret);
		Undo(1);
		return 0;
	}
	running = 1;
	plat_log("audio: 48000 Hz stereo");
	return 1;
}

void ps3_audio_push(const int16_t *pcm, int frames)
{
	if (running) ring_write(&ring, pcm, frames);
}

void ps3_audio_mute(int on) { muted = on; }

int ps3_audio_fill(void) { return running ? (int)ring_fill(&ring) : -1; }
unsigned ps3_audio_underruns(void) { return underruns; }

void ps3_audio_shutdown(void)
{
	u64 rv;
	if (!running) return;
	running = 0;
	feed_quit = 1;
	sysThreadJoin(feed_thread, &rv);
	audioPortStop(port_id);
	audioRemoveNotifyEventQueue(port_key);
	sysEventQueueDestroy(port_queue, 0);
	audioPortClose(port_id);
	audioQuit();
}
