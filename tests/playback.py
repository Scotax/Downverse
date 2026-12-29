"""Run the real hidden WebView2 control against a local, synthetic playback page."""
import http.server
from pathlib import Path
import subprocess
import tempfile
import threading
import time
import shutil

base = Path(__file__).resolve().parents[1]
class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path == "/choose.html":
            mime="text/html"
            data=b"""<title>Manual lesson</title>
            <video preload="none" src="/first.mp4" width="260" height="120"></video>
            <video preload="none" src="/second.mp4" width="260" height="120"></video>
            <a href="/third.mp4" style="display:block">Other lesson</a>"""
        elif self.path == "/filter.html":
            mime="text/html"
            data=b"""<title>Check</title><script src="/ad-shield/e/mock.js"></script>
            <script src="/control.js"></script>"""
        elif self.path in ("/ad-shield/e/mock.js","/control.js"):
            mime="text/javascript"
            data=b"document.title+=' control'" if self.path=="/control.js" else b"document.title+=' ad'"
        elif self.path == "/lab.html":
            mime = "text/html"
            data = b"""<!doctype html><title>Local playback test</title>
            <video muted autoplay id="clip"></video>
            <script>
            const player=document.querySelector('video');
            player.muted=true;
            player.onplaying=async()=>{
               await fetch('/private?token=private');
               await fetch('/resource');
               const more=document.createElement('video');
               more.preload='none'; more.src='/late.webm';
               document.body.appendChild(more);
               const host=document.createElement('div');
               document.body.appendChild(host);
               host.attachShadow({mode:"open"}).innerHTML='<video preload="none" src="/shadow.mp4"></video>';
            };
            player.src = '/start';
            player.play();
            </script>"""
        elif self.path == "/dynamic.html":
            mime = "text/html"
            data = b"""<title>Live player</title><div id="player"></div>
            <script>setTimeout(()=>document.querySelector('#player').dataset.vimeoId='2000000033',300)</script>"""
        elif self.path in ("/remember.html", "/check.html"):
            mime = "text/html"
            item = "returning" if "drift_test=ok" in self.headers.get("Cookie", "") else "guest"
            data = f'<video preload="none" src="/{item}.mp4"></video>'.encode()
        elif self.path in ["/resource", "/start","/private?token=private"]:
            data = clip
            mime = "video/mp4"
        else:
            self.send_error(404)
            return
        self.send_response(200)
        if self.path == "/remember.html":
            self.send_header("Set-Cookie", "drift_test=ok; Path=/; Max-Age=3600; HttpOnly; SameSite=Lax")
        self.send_header("Content-Type",mime)
        self.send_header("Content-Length",str(len(data)))
        self.end_headers()
        self.wfile.write(data)

root=Path(tempfile.mkdtemp(prefix="drift-web-test-",dir=base/"build"))
try:
    subprocess.run(["ffmpeg","-v","error","-f","lavfi","-i","testsrc2=size=320x180:rate=24","-an","-t","3","-movflags","faststart","-c:v","libx264",root/"silent.mp4"],check=True)
    clip=(root/"silent.mp4").read_bytes()
    with http.server.ThreadingHTTPServer(("127.0.0.1",0),Handler) as server:
        threading.Thread(target=server.serve_forever,daemon=True).start()
        try:
            subprocess.run([base/"build"/"Test.exe","--browser",f"http://127.0.0.1:{server.server_port}/",root],check=True,timeout=100)
        finally:
            server.shutdown()
finally:
    assert root.resolve().parent==(base/"build").resolve() and root.name.startswith("drift-web-test-") and not root.is_symlink()
    for _ in range(15):
        try:
            shutil.rmtree(root)
            break
        except OSError:
            time.sleep(.4)
