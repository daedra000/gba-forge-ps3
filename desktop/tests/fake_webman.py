#!/usr/bin/env python3
"""A stand-in for webMAN MOD on a PS3, for the desktop app's Send to PS3 tests: an FTP server
(port 21: USER PASS TYPE CWD MKD SIZE DELE RNFR RNTO PASV STOR RETR QUIT) on an in-memory
/dev_hdd0, and the web server (port 80): GET /install.ps3/<pkg path> "installs" it (makes the
game's folder from the title ID in the PKG's name: EBOOT.BIN at once, then, as a real install's
last file, rom.gba 2 s later; the PKG isn't decrypted, so the test says beforehand what the
ROM's size and CRC are: GET /fake-next-install/<size>/<crc>), GET /fake-state lists every file
with its size and SHA-1. Like lv2, RNTO won't rename over a file that exists.
    python -I desktop/tests/fake_webman.py [bind address]
build.sh runs it with Windows' Python on 127.0.0.1 (no WSL relay in between) and stops it with
GET /fake-quit; it also stops by itself after 5 minutes.
A game GBAF00003 with a save is not there at the start; /dev_hdd0/game exists."""
import hashlib, json, os, socket, socketserver, threading, http.server, re, sys

files = {}                       # path -> bytes
dirs = {"/", "/dev_hdd0", "/dev_hdd0/game"}
lock = threading.Lock()
installs = []
next_install = (0, "00000000")

def parent(p): return p.rsplit("/", 1)[0] or "/"

class Ftp(socketserver.StreamRequestHandler):
    def send(self, s): self.wfile.write((s + "\r\n").encode())
    def handle(self):
        self.send("220 fake webMAN")
        cwd, pasv, rnfr = "/", None, None
        while True:
            line = self.rfile.readline()
            if not line: return
            cmd, _, arg = line.decode().strip().partition(" ")
            cmd = cmd.upper()
            with lock:
                if cmd == "USER": self.send("331 password")
                elif cmd == "PASS": self.send("230 in")
                elif cmd == "TYPE": self.send("200 ok")
                elif cmd == "CWD":
                    if arg in dirs: cwd = arg; self.send("250 ok")
                    else: self.send("550 no such folder")
                elif cmd == "MKD":
                    if parent(arg) in dirs: dirs.add(arg); self.send('257 "%s"' % arg)
                    else: self.send("550 no parent")
                elif cmd == "SIZE":
                    if arg in files: self.send("213 %d" % len(files[arg]))
                    else: self.send("550 no file")
                elif cmd == "DELE":
                    if arg in files: files.pop(arg); self.send("250 deleted")
                    else: self.send("550 no file")
                elif cmd == "RNFR":
                    if arg in files: rnfr = arg; self.send("350 ready")
                    else: rnfr = None; self.send("550 no file")
                elif cmd == "RNTO":
                    if rnfr is None: self.send("503 RNFR first")
                    elif arg in files or parent(arg) not in dirs: self.send("550 can't")
                    else: files[arg] = files.pop(rnfr); rnfr = None; self.send("250 renamed")
                elif cmd == "QUIT": self.send("221 bye"); return
            if cmd == "PASV":
                pasv = socket.socket(); pasv.bind((BIND, 0)); pasv.listen(1)
                port = pasv.getsockname()[1]
                self.send("227 Entering Passive Mode (127,0,0,1,%d,%d)" % (port // 256, port % 256))
            elif cmd == "STOR":
                if parent(arg) not in dirs: self.send("553 no folder"); continue
                self.send("150 send it")
                conn, _ = pasv.accept()
                data = b""
                while True:
                    b = conn.recv(1 << 16)
                    if not b: break
                    data += b
                conn.close(); pasv.close()
                with lock: files[arg] = data
                self.send("226 stored")
            elif cmd == "RETR":
                with lock: data = files.get(arg)
                if data is None: self.send("550 no file"); continue
                self.send("150 here it comes")
                conn, _ = pasv.accept()
                conn.sendall(data); conn.close(); pasv.close()
                self.send("226 sent")
            elif cmd not in ("USER", "PASS", "TYPE", "CWD", "MKD", "SIZE", "DELE", "RNFR", "RNTO"):
                self.send("502 not here")

class Web(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        global next_install
        if self.path.startswith("/install.ps3/"):
            pkg = self.path[len("/install.ps3"):]
            m = re.search(r"/([A-Z]{4}[0-9]{5})\.pkg$", pkg)
            with lock:
                ok = pkg in files and m
                if ok:
                    game = "/dev_hdd0/game/" + m.group(1)
                    for d in (game, game + "/USRDIR"): dirs.add(d)
                    files[game + "/USRDIR/EBOOT.BIN"] = b"installed from " + pkg.encode()
                    installs.append(pkg)
                    size, crc = next_install
                    def rest(game=game, size=size, crc=crc):
                        with lock:
                            files[game + "/USRDIR/gbaforge.ini"] = ("[gbaforge]\nformat = 1\n\n[game]\ntitle = Installed\nrom_crc32 = %s\n" % crc).encode()
                            files[game + "/USRDIR/rom.gba"] = b"\0" * size
                    threading.Timer(2.0, rest).start()
            self.send_response(200 if ok else 404); self.end_headers()
            self.wfile.write(b"installing" if ok else b"no such pkg")
        elif self.path.startswith("/fake-next-install/"):
            size, crc = self.path.split("/")[2:4]
            next_install = (int(size), crc.upper())
            self.send_response(200); self.end_headers()
        elif self.path.startswith("/fake-seed-game/"):
            # a folder that isn't a GBA Forge game (a disc game's update, say): no gbaforge.ini
            game = self.path[len("/fake-seed-game"):]
            with lock:
                for d in (game, game + "/USRDIR"): dirs.add(d)
                files[game + "/USRDIR/EBOOT.BIN"] = b"someone else's game"
            self.send_response(200); self.end_headers()
        elif self.path == "/fake-quit":
            self.send_response(200); self.end_headers()
            threading.Thread(target=lambda: (web.shutdown(), ftp.shutdown()), daemon=True).start()
        elif self.path == "/fake-state":
            with lock:
                st = {"dirs": sorted(dirs), "installs": installs,
                      "files": {p: [len(d), hashlib.sha1(d).hexdigest()] for p, d in files.items()}}
            body = json.dumps(st).encode()
            self.send_response(200); self.end_headers(); self.wfile.write(body)
        elif self.path.startswith("/fake-seed-save/"):
            game = self.path[len("/fake-seed-save"):]
            with lock:
                for d in (game + "/USRDIR", game + "/USRDIR/saves"): dirs.add(d)
                files[game + "/USRDIR/saves/rom.sav"] = b"\x42" * 32768
            self.send_response(200); self.end_headers()
        else:
            self.send_response(404); self.end_headers()

# (no SO_REUSEADDR on Windows: there it lets a second copy share the ports and steal connections)
REUSE = os.name != "nt"
class TS(socketserver.ThreadingTCPServer): allow_reuse_address = REUSE; daemon_threads = True
class HS(http.server.ThreadingHTTPServer): allow_reuse_address = REUSE

BIND = sys.argv[1] if len(sys.argv) > 1 else "0.0.0.0"
ftp = TS((BIND, 21), Ftp)
web = HS((BIND, 80), Web)
threading.Thread(target=ftp.serve_forever, daemon=True).start()
# never left running: it stops by itself after 5 minutes
stop = threading.Timer(300, lambda: (web.shutdown(), ftp.shutdown()))
stop.daemon = True		# (a quit ends the process at once, not 5 minutes later)
stop.start()
print("fake webMAN on :21 and :80", flush=True)
web.serve_forever()
