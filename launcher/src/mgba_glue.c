/*
mgba_glue.c: what mGBA's CMake build would generate (src/core/version.c.in), and the file
backends PSL1GHT doesn't have: the launcher reads and writes files itself and hands the
core memory VFiles (ps3gba does the same: no mmap here).
*/
#include <mgba-util/vfs.h>

const char* const gitCommit = "26b7884bc25a5933960f3cdcd98bac1ae14d42e2";
const char* const gitCommitShort = "26b7884";
const char* const gitBranch = "0.10.5";
const int gitRevision = -1;
const char* const binaryName = "mgba";
const char* const projectName = "mGBA";
const char* const projectVersion = "0.10.5";

struct VFile* VFileOpenFD(const char* path, int flags)
{
	(void)path;
	(void)flags;
	return NULL;
}

struct VDir* VDirOpen(const char* path)
{
	(void)path;
	return NULL;
}
