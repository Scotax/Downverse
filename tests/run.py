"""Exercise the real app against a silent clip served only on loopback."""
import http.server
import pathlib
import shutil
import subprocess
import tempfile
import threading
import time
from functools import partial

base = pathlib.Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory(dir=base / "build") as temp:
    root = pathlib.Path(temp)
    out = root / "Test & output"
    subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=24",
                    "-f", "lavfi", "-i", "anullsrc", "-t", "2", "-c:v", "libx264", "-c:a", "aac",
                    root / "sample.mp4"], check=True)
    for name in ["second.mp4", "audio.mp4", "lesson-sample.mp4", "lesson-second.mp4"]:
        shutil.copyfile(root / "sample.mp4", root / name)
    (root / "playlist.html").write_text('<html><head><title>Drift playlist</title></head><body>'
                                       '<video src="/sample.mp4" controls></video>'
                                       '<video src="/second.mp4" controls></video><video src="/audio.mp4" controls></video></body></html>')
    subprocess.run(["ffmpeg", "-v","error","-i",root/"sample.mp4","-frames:v","1",root/"poster.jpg"],check=True)
    (root/"poster.html").write_text('<html><head><title>Artwork</title></head><body><video controls poster="/poster.jpg" src="/sample.mp4"></video></body></html>')
    (root/"chapters.txt").write_text(";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=0\nEND=1000\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1000\nSTART=1000\nEND=2000\ntitle=Two\n")
    subprocess.run(["ffmpeg","-v","error","-i",root/"sample.mp4","-i",root/"chapters.txt","-map_metadata","1","-map_chapters","1","-codec","copy",root/"chapters.mkv"],check=True)
    (root/"retry.html").write_text((root/"playlist.html").read_text().replace("second.mp4","repair.mp4").replace('<video src="/audio.mp4" controls></video>', ''))
    (root/"class.html").write_text('<title>Lesson 6</title><video src="/auto.mp4"></video><video src="/ads/preview.mp4"></video>')
    (root/"another.html").write_text('<video src="/second.mp4"></video>')
    shutil.copyfile(root/"sample.mp4",root/"auto.mp4")
    (root/"embedded.html").write_text('<title>Workshop</title><video src="./lesson-sample.mp4"></video><video><source src="/lesson-second.mp4"></video>')
    subprocess.run(["ffmpeg","-v","error","-i",root/"sample.mp4","-c:v","libx264","-g","6","-c:a","copy","-f","hls","-hls_time","0.25","-hls_list_size","0",root/"parts.m3u8"],check=True)
    # One episode, two playback requests. The master URL supplies no useful name.
    (root/"episode.html").write_text("""<title>Harbour Lights Episode 1 English Sub/Dub - Cinema</title>
        <h2>Episode 1: First Light</h2><h3>Episode 2: Another Day</h3>
        <script>setTimeout(async()=>{await fetch('opaque.txt');await fetch('parts.m3u8')},400)</script>""")
    (root/"late.html").write_text("""<title>Another lesson</title>
        <script>setTimeout(()=>fetch('second.mp4'),500)</script>""")
    (root/"opaque.txt").write_text("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=200000,RESOLUTION=320x180\nparts.m3u8\n")
    lock=threading.Lock()
    active=peak=0
    class EmbeddedHandler(http.server.SimpleHTTPRequestHandler):
        def guess_type(self,path):
            if path.endswith(("opaque.txt",".m3u8")): return "application/vnd.apple.mpegurl"
            return super().guess_type(path)
        def do_GET(self):
            if self.path.startswith("/auto.mp4") and self.headers.get("Referer") != f"http://127.0.0.1:{self.server.server_port}/class.html":
                self.send_error(403)
                return
            if self.path.startswith("/lesson-") and self.headers.get("Referer") != f"http://127.0.0.1:{self.server.server_port}/embedded.html":
                self.send_error(403)
                return
            global active,peak
            if self.path.endswith(".ts"):
                with lock:
                    active+=1
                    peak=max(peak,active)
                try:
                    time.sleep(.22)
                    super().do_GET()
                finally:
                    with lock:
                        active-=1
            else:
                super().do_GET()
    handler = partial(EmbeddedHandler, directory=temp)
    with http.server.ThreadingHTTPServer(("127.0.0.1", 0), handler) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        subprocess.run([base / "build" / "Test.exe", f"http://127.0.0.1:{server.server_port}/", out],
                       cwd=base, check=True, timeout=280)
        server.shutdown()
        assert peak>1, peak
        print("OK parallel HLS retrieval, peak concurrent requests",peak)
    for item in out.iterdir():
        if item.is_dir() or item.suffix==".jpg": continue
        streams = subprocess.check_output(["ffprobe", "-v", "error", "-show_entries", "stream=codec_name",
                                           "-of", "csv=p=0", item], text=True).split()
        if item.suffix == ".webm":
            assert streams[0] in ("vp8", "vp9", "av1") and streams[1] in ("opus", "vorbis"), streams
        else:
            assert streams == (["mp3"] if item.suffix == ".mp3" else ["h264", "aac"]), streams
        print(item.name, streams)
