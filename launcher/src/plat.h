/*
plat.h: what the launcher needs from the machine (src/ps3 on the console, tests/ on the PC).
*/
#ifndef PLAT_H
#define PLAT_H

#include <stdint.h>
#include <stddef.h>

// ---- log: USRDIR/gbaforge_log.txt (the run before: gbaforge_log_prev.txt) ----
// lines go straight to lv2 (no stdio buffer); plat_mark also syncs to disk, so after
// a freeze the log ends where it stopped
void plat_log(const char *fmt, ...) __attribute__((format(printf, 1, 2)));
void plat_mark(const char *fmt, ...) __attribute__((format(printf, 1, 2)));
// a fatal error: into the log and USRDIR/gbaforge_crash.txt
void plat_crash(const char *fmt, ...) __attribute__((format(printf, 1, 2)));

// ---- files (absolute paths) ----
unsigned char *fs_read_all(const char *path, size_t *len);	// NULL if it can't; caller frees; NUL after the end
int fs_write_atomic(const char *path, const void *data, size_t len);	// tmp + fsync + rename; 1 on success
// the first max bytes (or all, if shorter); NULL if it can't. Caller frees
unsigned char *fs_read_part(const char *path, size_t max, size_t *len);
int fs_exists(const char *path);
long long fs_size(const char *path);		// -1 if it isn't there
long long fs_mtime(const char *path);		// last written, seconds since 1970 UTC; 0 if it isn't there
void fs_mkdir(const char *path);

// ---- time ----
uint64_t plat_time_us(void);

#endif
