/*
sys_ps3.c: plat.h on the PS3. The log is PS3 World's (dsTester's main_ps3.c): every line
written with lv2's own calls, so nothing waits in a buffer when the console freezes.
*/
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdarg.h>

#include <ppu-types.h>
#include <lv2/systime.h>
#include <sys/file.h>
#include <lv2/sysfs.h>
#include <sys/mutex.h>

#include "../plat.h"
#include "ps3.h"

#define LOG_CLEAN "-- clean exit --"

static char log_path[300], log_prev[300], crash_path[300];
static s32 log_fd = -1;
static sys_mutex_t log_lock;
static int log_lock_made;

uint64_t plat_time_us(void) { return sysGetSystemTime(); }

/*
==================
Log
==================
*/
static void Log_Line(int sync, const char *fmt, va_list ap)
{
	char line[1024];
	int n = snprintf(line, sizeof(line), "[%8.3f] ", sysGetSystemTime() / 1000000.0);
	vsnprintf(line + n, sizeof(line) - n - 1, fmt, ap);
	n = strlen(line);
	line[n++] = '\n';
	if (log_lock_made) sysMutexLock(log_lock, 0);
	if (log_fd >= 0) {
		u64 w = 0;
		sysLv2FsWrite(log_fd, line, n, &w);
		if (sync) sysLv2FsFsync(log_fd);
	}
	if (log_lock_made) sysMutexUnlock(log_lock);
}

void plat_log(const char *fmt, ...)
{
	va_list ap;
	va_start(ap, fmt);
	Log_Line(0, fmt, ap);
	va_end(ap);
}

void plat_mark(const char *fmt, ...)
{
	va_list ap;
	va_start(ap, fmt);
	Log_Line(1, fmt, ap);
	va_end(ap);
}

void plat_crash(const char *fmt, ...)
{
	char msg[768], text[900];
	va_list ap;
	va_start(ap, fmt);
	vsnprintf(msg, sizeof(msg), fmt, ap);
	va_end(ap);
	plat_mark("FATAL: %s", msg);
	snprintf(text, sizeof(text), "GBA Forge launcher %s\n[%.3f s] %s\nSee gbaforge_log.txt for the steps before it.\n",
		LAUNCHER_VERSION, sysGetSystemTime() / 1e6, msg);
	if (crash_path[0]) fs_write_atomic(crash_path, text, strlen(text));
}

// did the run before get to its clean exit? -1: there's no log (the first run)
static int Prev_Clean(void)
{
	size_t len;
	unsigned char *d = fs_read_all(log_prev, &len);
	if (!d) return -1;
	int clean = strstr((char *)d, LOG_CLEAN) != NULL;
	free(d);
	return clean;
}

void ps3_log_open(const char *usrdir)
{
	snprintf(log_path, sizeof(log_path), "%s/gbaforge_log.txt", usrdir);
	snprintf(log_prev, sizeof(log_prev), "%s/gbaforge_log_prev.txt", usrdir);
	snprintf(crash_path, sizeof(crash_path), "%s/gbaforge_crash.txt", usrdir);
	sys_mutex_attr_t attr;
	sysMutexAttrInitialize(attr);
	if (sysMutexCreate(&log_lock, &attr) == 0) log_lock_made = 1;
	sysLv2FsUnlink(log_prev);
	sysLv2FsRename(log_path, log_prev);
	if (sysLv2FsOpen(log_path, SYS_O_WRONLY | SYS_O_CREAT | SYS_O_TRUNC, &log_fd, 0666, NULL, 0) != 0)
		log_fd = -1;
	if (Prev_Clean() == 0)
		plat_mark("NOTE: the last run didn't exit cleanly: gbaforge_log_prev.txt ends where it stopped");
}

void ps3_log_close(void)
{
	plat_mark(LOG_CLEAN);
	if (log_lock_made) sysMutexLock(log_lock, 0);
	if (log_fd >= 0) { sysLv2FsClose(log_fd); log_fd = -1; }
	if (log_lock_made) sysMutexUnlock(log_lock);
}

/*
==================
Files
==================
*/
// A write goes to path.part, is synced, then renamed path.tmp: so a path.tmp is always whole. A
// write cut off between its unlink and its rename (power lost) leaves path.tmp and no path: the
// rename is finished here, so no slot, auto.ss or backup is lost. (A path.part is one cut off
// while it was written: never used.) Every read goes through here
static void Recover(const char *path)
{
	sysFSStat st;
	char tmp[320];
	if (sysLv2FsStat(path, &st) == 0) return;
	snprintf(tmp, sizeof(tmp), "%s.tmp", path);
	if (sysLv2FsStat(tmp, &st) != 0) return;
	if (sysLv2FsRename(tmp, path) == 0) plat_mark("file: recovered %s from its .tmp", path);
}

unsigned char *fs_read_all(const char *path, size_t *len)
{
	sysFSStat st;
	s32 fd = -1;
	if (len) *len = 0;
	Recover(path);
	if (sysLv2FsStat(path, &st) != 0) return NULL;
	if (sysLv2FsOpen(path, SYS_O_RDONLY, &fd, 0, NULL, 0) != 0 || fd < 0) return NULL;
	u64 size = st.st_size, got = 0;
	unsigned char *buf = malloc(size + 1);
	if (!buf) { sysLv2FsClose(fd); return NULL; }
	while (got < size) {
		u64 n = 0;
		if (sysLv2FsRead(fd, buf + got, size - got, &n) != 0 || n == 0) break;
		got += n;
	}
	sysLv2FsClose(fd);
	if (got != size) { free(buf); return NULL; }
	buf[size] = 0;
	if (len) *len = size;
	return buf;
}

unsigned char *fs_read_part(const char *path, size_t max, size_t *len)
{
	s32 fd = -1;
	if (len) *len = 0;
	Recover(path);
	if (sysLv2FsOpen(path, SYS_O_RDONLY, &fd, 0, NULL, 0) != 0 || fd < 0) return NULL;
	unsigned char *buf = malloc(max + 1);
	u64 got = 0;
	while (buf && got < max) {
		u64 n = 0;
		if (sysLv2FsRead(fd, buf + got, max - got, &n) != 0 || n == 0) break;
		got += n;
	}
	sysLv2FsClose(fd);
	if (!buf) return NULL;
	buf[got] = 0;
	if (len) *len = got;
	return buf;
}

int fs_write_atomic(const char *path, const void *data, size_t len)
{
	char part[320], tmp[320];
	s32 fd = -1;
	snprintf(part, sizeof(part), "%s.part", path);
	snprintf(tmp, sizeof(tmp), "%s.tmp", path);
	if (sysLv2FsOpen(part, SYS_O_WRONLY | SYS_O_CREAT | SYS_O_TRUNC, &fd, 0666, NULL, 0) != 0 || fd < 0)
		return 0;
	u64 done = 0;
	while (done < len) {
		u64 w = 0;
		if (sysLv2FsWrite(fd, (const char *)data + done, len - done, &w) != 0 || w == 0) break;
		done += w;
	}
	int synced = sysLv2FsFsync(fd) == 0;
	sysLv2FsClose(fd);
	if (done != len || !synced) { sysLv2FsUnlink(part); return 0; }
	// (lv2's rename won't replace a file)
	sysLv2FsUnlink(tmp);
	if (sysLv2FsRename(part, tmp) != 0) { sysLv2FsUnlink(part); return 0; }
	sysLv2FsUnlink(path);
	return sysLv2FsRename(tmp, path) == 0;
}

int fs_exists(const char *path)
{
	sysFSStat st;
	return sysLv2FsStat(path, &st) == 0;
}

long long fs_size(const char *path)
{
	sysFSStat st;
	return sysLv2FsStat(path, &st) == 0 ? (long long)st.st_size : -1;
}

long long fs_mtime(const char *path)
{
	sysFSStat st;
	Recover(path);
	return sysLv2FsStat(path, &st) == 0 ? (long long)st.st_mtime : 0;
}

void fs_mkdir(const char *path)
{
	if (!fs_exists(path)) sysLv2FsMkdir(path, 0777);
}
