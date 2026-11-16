#!/usr/bin/env python3
"""A stand-in for webMAN MOD on a PS3, for the desktop app's Send to PS3 tests: an FTP server
(port 21: USER PASS TYPE CWD MKD SIZE DELE PASV STOR QUIT) on an in-memory /dev_hdd0, and the
web server (port 80): GET /install.ps3/<pkg path> "installs" it (makes the game's folder from
the title ID in the PKG's name), GET /fake-state lists every file with its size and SHA-1.
    python -I desktop/tests/fake_webman.py [bind address]
build.sh runs it with Windows' Python on 127.0.0.1 (no WSL relay in between) and stops it with
GET /fake-quit; it also stops by itself after 5 minutes.
A game GBAF00003 with a save is not there at the start; /dev_hdd0/game exists."""
import hashlib, json, os, socket, socketserver, threading, http.server, re, sys

files = {}                       # path -> bytes
dirs = {"/", "/dev_hdd0", "/dev_hdd0/game"}
lock = threading.Lock()
installs = []

def parent(p): return p.rsplit("/", 1)[0] or "/"

class Ftp(socketserver.StreamRequestHandler):
    def send(self, s): self.wfile.write((s + "\r\n").encode())
    def handle(self):
        self.send("220 fake webMAN")
        cwd, pasv = "/", None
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
                    files.pop(arg, None); self.send("250 deleted")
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
            elif cmd not in ("USER", "PASS", "TYPE", "CWD", "MKD", "SIZE", "DELE"):
                self.send("502 not here")

class Web(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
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
            self.send_response(200 if ok else 404); self.end_headers()
            self.wfile.write(b"installing" if ok else b"no such pkg")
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
