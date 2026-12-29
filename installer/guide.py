from reportlab.pdfgen.canvas import Canvas
from reportlab.lib.colors import HexColor
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from pypdf import PdfReader
from pathlib import Path
from textwrap import wrap

out = Path('release/Quick-Start.pdf')
pdfmetrics.registerFont(TTFont('Regular', 'C:/Windows/Fonts/segoeui.ttf'))
pdfmetrics.registerFont(TTFont('Heading', 'C:/Windows/Fonts/seguisb.ttf'))
c=Canvas(str(out),pagesize=(595,842))
c.setTitle("Downverse 10.0 | Quick start")
c.setAuthor("Downverse")
ink='#191D32'
violet='#6244DF'
def label(x,y,text,pt=11,color=ink,font='Regular'):
    c.setFont(font,pt)
    c.setFillColor(HexColor(color))
    c.drawString(x,y,text)
def rule(y):
    c.setStrokeColor(HexColor('#DCDDEA'))
    c.line(44,y,551,y)
c.setFillColor(HexColor('#171929'))
c.rect(0,695,595,147,fill=1,stroke=0)
label(44,798,'WINDOWS    /    QUICK START',11,'#C3B7FF','Heading')
c.drawImage('extension/icon128.png',44,740,width=43,height=43,mask='auto')
label(100,751,'Downverse   /   10.0 Stable',30,'#FFFFFF','Heading')
label(44,722,'Extract the ZIP first, then open Downverse.exe. Allow time for the first launch.',12,'#E3E2EF')
def section(n,y,title,lines):
    label(44,y,n,14,violet,'Heading')
    label(80,y,title,16,ink,'Heading')
    for i,t in enumerate(lines):
        assert pdfmetrics.stringWidth(t,'Regular',11) < 468, t
        label(80,y-23-i*16,t)
    rule(y-39-(len(lines)-1)*16)
section('01',659,'Build a download batch',[
    'Paste a player URL in Add links and its host page in Embedding page. A pair makes',
    'one download. Paste yt-dlp commands on separate lines or open Cards to edit',
    'each title, format and quality. Choose Start downloads to queue your selections.'])
section('02',548,'Find a video and download it',[
    'Have only the web page? Paste it into Embedding page and choose Find videos.',
    'If needed, use Scan in browser, sign in, press Play and choose Review links.',
    'Select the video, click Use links, choose the output and press Download.'])
section('03',437,'Choose a browser profile',[
    'In Browser, choose a profile before opening a new tab. Navigate to a trusted page',
    'and press Play. Select a player in the side panel and add it to Downloads.',
    'Private tabs do not use your saved site sessions.'])
section('04',326,'Study offline',[
    'Create a course and add local files or download cards. Choose Study for playback,',
    'bookmarks and notes. Open an SRT or use Transcribe to see key excerpts under',
    'Summary. Double-click a line to seek. Subtitles also offers Transcribe to SRT.'])
section('05',215,'Tune transfer speed',[
    'High throughput in Settings downloads multiple segments together when supported.',
    'Leave speed limits empty for uncapped transfers. Source limits and your connection',
    'affect actual speed. Low memory mode reduces work in the background.'])
label(44,91,'Use media you have permission to save. To sign out, open Settings and clear saved site data.',10,'#575F79')
label(44,57,'DOWNVERSE   /   LOCAL BUILD',10,violet,'Heading')
label(521,57,'1 / 1',10,ink,'Heading')
c.showPage()
c.save()
assert 'Transcribe to SRT' in PdfReader(out).pages[0].extract_text()
