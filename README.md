<img src="docs/mark.svg" width="76" alt="Downverse logo">

# Downverse 10.0 Stable

A Windows x64 desktop app for downloading authorized media, organizing lecture recordings and studying offline. Built with C#, WPF, yt-dlp, FFmpeg and WebView2.

![Download workspace](docs/home.png)

## Start here

- **Already have the Windows build?** Open Downverse.exe. For a playlist, paste its link and choose Download playlist.
- **Working from source?** Run **./build.ps1 -Lite** in PowerShell on Windows with .NET Framework 4.8. The first build downloads two pinned NuGet dependencies and the official uBlock Origin Lite package for Edge. The build checks all three hashes. For media work, put yt-dlp, FFmpeg and FFprobe on PATH, and use a compatible JavaScript runtime. The in-app browser uses the Edge WebView2 runtime.
- **Preparing a release?** Read [Publishing](docs/Publishing.md). This repository excludes executables, downloaded dependencies, models, caches and user profiles.

## New in 10.0

### Choose a video in the browser

Paste a page in **Downloads** and choose **Manual browser** beside **Paste page**. For a batch, choose which page to open. You can also open the manual browser from a result with no match. Use **Back**, **Forward**, **Reload**, or the address bar to reach the video.

- Press Play and check the stream you want in the side panel.
- Choose **Pick on page** to show purple labels on players and recognized media links. Click one label, then verify the selected address. The labels disappear after 45 seconds. Some embedded players only expose a stream after you start playback.
- If you already have the media URL, choose **Add URL**. Private tokens and protected playback are excluded.
- Choose **Use selected** to return to Downloads with the viewing page attached. When you open the picker from review, choose **Confirm selection** instead. Closing the window cancels the selection.

Downverse includes [uBlock Origin Lite for Edge](https://github.com/uBlockOrigin/uBOL-home/releases/tag/2026.1228.1533) in the interactive Browser and Manual browser. The sidebar reports its status once a page opens. The extension uses its default rules in saved profiles. Private sessions, automatic scans and downloads do not use it. The packaged version is pinned at build time. The extension and its license are unpacked under the Downverse browser data folder on first use.

### Scan several links at once

1. In **Downloads → Add links**, paste one webpage or video URL per line. Choose **Scan links**. If the automatic check has finished, choose **View links**. Lists of up to 12 inputs start checking automatically. For longer lists, **Scan links** checks the entire list.
2. Check the results in paste order. Clear matches are selected automatically. Choose **Review** to pick videos on a page with multiple players. **Select all** includes matches across all result pages and skips identified previews and listed quality variants. **Manual browser** is available for a page that needs Play or a sign-in.
3. **Copy links** and **Save .txt** output just the selected URLs, one per line, with duplicates removed. Some players need their embedding page. **Use links** sends the selected results to Downloads with those pages and titles attached. **Cancel** leaves your input alone. Scanning and exporting do not start downloads.

Downverse checks up to three pages at once, including at most two temporary browsers. An unavailable page does not prevent copying results from other pages. Editing the input cancels pending checks. Some stream URLs expire.

### Automatic video detection

Paste the page you watch in **Downloads**. When there is one clear match, Downverse fills in the media address and keeps the page it came from. Check the result and click **Download**. For multiple choices, use **Review**. Pasting alone never starts a download.

When a page creates its player with JavaScript, Downverse can load it in a muted, temporary browser. If the main HLS playlist lists the other detected streams as quality options, Downverse selects the main playlist. You can click **Download** while the check is running. Unrelated streams still need a choice in **Review**. For a site that needs a sign-in or a click on Play, use **Browser scan**.

For hands-free input from the clipboard, enable **Settings → Watch clipboard on Downloads when empty**. Copy a link and return to an empty Downloads screen. The clipboard option is off by default and runs only while that screen has focus outside Private mode.

### Automatic titles

Paste one video or playlist link and look under **Output → Title**. When the source supplies a name, Downverse fills the field and marks it **Auto**. Use **Copy title** to copy the text. Type in the field to rename the file. Clearing your edit and leaving the field restores the detected name. Direct links keep your usual filename settings and each playlist entry keeps its own title.

For an embedded stream, Downverse uses the page name in the queue, filename, history and title tag when metadata is enabled. It can turn “Harbour Lights Episode 1 English Sub/Dub” into **Harbour Lights - Episode 01** and include an episode subtitle when a visible heading uniquely matches the episode number. Your own title always takes priority. Existing files keep their names.

For multiple links, open **Cards** to see the individual titles. The shared field is for an optional batch name. Automatic previews run for batches of up to 12 links or the first 12 cards. A page or player title can appear while you choose an embedded video. A title in pasted iframe code works even before the preview finishes.

Private mode, low memory mode and disabling automatic previews stop background lookups. Use **Preview & select** for a manual check. If the source supplies no title, you can still enter one yourself.

### Download cards

Paste a batch, then choose **Cards** to edit each URL, referring page, title, format and quality. Add or remove cards, select a course, and start the batch. Use **Keep in Downloads** to review first. Edit card settings by reopening Cards. **Import CSV or text** accepts one command per line or CSV and TSV columns in the order shown in [the sample](docs/sample.csv). Replace the example addresses with media you can save. Use **Find videos** for pages that contain players.

![Two download cards](docs/cards.png)

### Playback and discovery

**Browser** offers tabs with back, forward, reload, live player discovery and bookmarks. Select Default, Study, Work or Private before opening a new tab. Each saved profile has separate site data. **Scan in browser** follows the most recently opened saved profile. The browser can discover open shadow roots and accessible nested players. Results favor known players and label likely previews. The star identifies a recognized player, with no promise of access. Bookmarks omit login queries and fragments. Clear saved browser sessions from Settings. Remove bookmarks separately.

### Courses and Study

Create a course and add local files, library items or downloads. Open **Study** for playback, resume position, timestamp bookmarks and notes. Double-click a transcript search hit to jump to it. The **Summary** button selects timestamped excerpts from different parts of the transcript by ranking the terms in each passage. Whisper runs locally. Review its text for accuracy. Export key excerpts, timestamps and notes as Markdown. Course records are stored locally. Removing a course keeps its media.

![Course workspace](docs/courses.png)

### Performance and upgrades

High throughput is on by default. A single supported segmented transfer can use up to 12 fragment requests. Simultaneous jobs divide a starting budget of 16 requests, and retrying jobs use fewer. A speed limit forces a single fragment worker. Leave both batch and scheduled limits empty for uncapped operation. Direct files, server throttling, disk speed and transcoding can limit throughput. Low memory mode skips background metadata lookups and thumbnail generation. Manual checks remain available.

The first run initializes a separate Downverse library from the older local preferences and history when available. The old queue stays with DownDock and copied automation rules start disabled. Existing default site sessions and verified media tools are shared. Close one version before opening the other. To move jobs, export the earlier queue to JSON, then import from the queue menu.

## Full offline build

Open **Downverse.exe** on 64-bit Windows. The executable contains the interface, yt-dlp, FFmpeg, FFprobe and Node.js. First launch extracts the tools under `%LocalAppData%\Drift\runtime2`. Allow about 520 MB for the extracted tools, plus your downloads. The app uses Windows .NET Framework 4.8. You can keep the executable anywhere you have access to it. No Python or terminal is required to run the app.

The main executable includes Whisper Tiny for offline subtitles. The first transcription extracts the verified model to the profile and requires another 78 MB. The version label 10.0 represents Windows file version 10.0.6.0. This is a locally tested Windows build. It has no Windows publisher signature.

## One video and its embedding page

- **A page containing a video** can go in **Add links** or by itself in **Embedding page**. Wait for detection or click **Download** to look for a player immediately. If the site requires interaction, use **Browser scan** or **Find videos → Scan in browser**. Sign in if needed, press Play and use **Use selected** or **Confirm selection**.
- **A video URL plus a page** go together. Put the player URL or iframe code in **Add links** and the web page that contains it in **Embedding page**. Choose **Download**. The second field supplies the referring page for each unpaired media link. It adds no extra queue item.
- **A yt-dlp command** goes in **Add links**. Downverse reads the media URL, embedding page, format and title. Review the fields and click **Download**. Put each command on its own line for a batch. Ordinary video and playlist links still work.
- Supported options are **--referer**, **--merge-output-format** (mp4, mkv or webm), and **-o** or **--output** with a simple filename. Downverse only reads these fields. It never runs a pasted shell command. Output stays in the **Save to** folder. Use links and media you have permission to save.

For example, replace both example URLs with your own before downloading.

```text
yt-dlp --referer "https://example.org/lesson" --merge-output-format mp4 -o "Course_01.%(ext)s" "https://media.example.org/video.mp4"
```

This example creates one queue item named Course_01. Settings such as **Also save MP3** can create additional outputs if enabled. Downverse retains the default browser profile and uses its own queue snapshot.

## Embedded videos, titles and sign-ins

- **For Vimeo**, paste the page where you watch the video. A single clear player fills the top field. If there are several, choose **Review**, select the Vimeo player, then **Use links** or **Start batch**. Downverse keeps the page with your selection for preview, download and retry. A standalone player link may omit required information. **Copy selected** copies only the media links.
- **To repair an old failed download**, open **Download details**. For an embed-only error, paste the page address under **Page where this video is embedded**. Choose **Find video on this page**. If needed, open **Scan in browser**, verify the address, sign in, press Play and choose **Confirm selection**. Downverse enables **Retry download** when it finds the matching player.
- Editing **Title** in the Output panel sets a filename and the embedded title when metadata is enabled. Leave it blank to keep the source name. Batches get numbers and playlists keep each item’s title. Choose **Title** beside a detected video to name it separately. Use **Save title** in the details of a paused, waiting or failed job to edit its future output. Files already saved keep their names.
- **Scan in browser** uses a separate Downverse profile on this Windows account. Site sign-ins are remembered by default for as long as the site allows. Choose **Private** before scanning for a temporary session. In **Settings → Site sign-ins**, turn off **Keep me signed in to sites in Downverse** to use temporary sessions by default. Select **Clear saved site data** to sign out of all sites in Downverse and clear the saved browser cache.

## Smart video detection

1. Paste a page into **Downloads**. Downverse accepts HTTP and HTTPS links, common domains without a scheme, and copied player embed snippets. Direct media, known sites and playlists keep their normal handling.
2. For batches of up to 12 links, Downverse checks ordinary webpages on paste. A unique player replaces the page URL, with the original referring address attached. For ambiguous matches in a batch, choose **View links** and then **Review**. Known preview clips, signed addresses and embedded playlists are excluded from automatic selection. For a single match, use **Review** to see the original page. Clear all choices and choose **Use links** to keep it. The page scan reads up to 2 MB of HTML and checks video and audio elements, common player frames, lazy loading attributes, media metadata and supported player configuration. If this first check finds no player on a page, the optional browser check can run the site's scripts. Disable **Settings → Automatically check players loaded by JavaScript** to keep the first check only. Turn off automatic previews in Settings or select Private before pasting for manual scanning.
3. In the review window, select the page and the media you want. **Preview** reads available titles, thumbnail, resolutions and size estimate from the selected source. Select all to include all candidates on the current page. A player and its underlying streams may represent the same video. Prefer the player link. Clear the selections on a page to keep its original URL.
4. For a player that loads on demand, select **Scan in browser**. Press Play in Downverse and wait for the count to update. Select **Confirm selection**, then **Use links**. Choose Video or Audio, format and quality. **Download** starts your batch. You can also copy selected URLs to the Windows clipboard. The options and queue work the same as for direct links.
5. The optional Chromium helper scans the active tab when you open its popup. If necessary, start playback first and click **Scan again**. Use **Copy selected**, then paste into Downloads. An embedded player and its referring page travel together as a yt-dlp description. Downverse reads this as one item. **Add selected** collects a list for later, with Vimeo pages collected as their page addresses. Use **Copy for Downverse** to copy that list. The helper uses visible player elements and the current document's resource timing entries. Cross-origin frames and unreported requests may be missing. Downverse's built-in browser can also find video responses without a file extension.

Microsoft Edge WebView2 stores site cookies and storage under %LocalAppData%\Drift\browser\SavedSites, including for the portable edition. Verify the HTTPS address before signing in. Downverse disables password saving and autofill. It does not import credentials from Chrome or send the browser session to yt-dlp. The automatic player check uses a temporary browser session separate from saved site sign-ins. The interactive browser and manual browser scan can use a saved profile. Sites may still ask you to sign in again.

Normal jobs store the selected media link and the containing page address without its query or fragment. For a player on another site Downverse sends just the containing site's origin as the referrer. Media links themselves can include parameters and expire. Use Private to exclude jobs from saved history and queue exports. Avoid sharing sensitive links.

Only save media you are allowed to download. Public embedded Vimeo and YouTube players, common media files and HLS/DASH manifests can be discovered. A result is a candidate, not a guarantee of download support. Login walls, DRM, session-bound resources, inaccessible frames and sites that block automated requests may prevent a download. If the browser is unavailable, direct links and page scans still work.

## Included tools

- **Downloads** recognizes playlist links automatically. Trim & more options lets you add more video or audio formats to each source. A row is created per output. Smart preview suggests a source resolution where size data exists. The suggestion reserves space for intermediate files. Select the actual quality in the dropdown.
- **Automation** saves daily or weekly jobs, folder watches and exact domain or file extension rules. The first matching rule sets destination and format for manual batches. Rule settings are captured when saved. The rules keep source links and paths in the local profile. Each run of a recurring playlist starts a fresh job. Missed repeats run once when Downverse reopens. A watched folder processes new and modified files at the top level after a short delay. Use different input and output folders. Keep Downverse running.
- **Automation** includes optional battery pause and automatic recovery on launch. Network detection uses Windows network availability. Temporary network errors are also retried. If unavailable streams fail, the optional alternative-format retry clears track and quality limits once. This can increase file size.
- **Dashboard and Statistics** show current transfer activity, recent and largest files, storage distribution, and downloads over 1, 7 and 30 calendar days. CPU uses the system counter. RAM and GPU refer to Downverse itself. A dash means a counter is unavailable. File matching uses SHA-256. Scan once before renaming older files. The scan can reconnect media renamed inside the original folder. It never deletes a duplicate.
- **Converter** has H.264, HEVC and AV1 profiles for MP4 and MKV, HDR tone mapping for HDR sources, audio denoising, audio-only silence removal, title and artist fields and a synthetic encoder benchmark. Auto tries hardware before software. Use Preview to select audio tracks. Save a preset to reuse settings.
- **Editor** adds frame stepping based on average frame rate, playhead splitting, flip, speed, text watermarks, vertical center crop and compression samples. Frame and GIF export use the original selection. Suggested thumbnails use representative frames. Chapter suggestions use scene and silence boundaries and nearby loaded captions. Chapter markers export to text. Inspect results before sharing.
- **Subtitles** creates and searches SRT files. Select local media and Transcribe to SRT. Choose a language or auto. To retime SRT or WebVTT, enter a signed time offset in seconds. To translate, supply a target language code. Translation requires a separately running local LibreTranslate service with the desired languages at http://127.0.0.1:5000/translate. Review machine-generated captions.
- **Settings** has custom accents, optional image backgrounds, panel opacity, base text sizes, simple mode and sidebar choices. Hindi and Odia are available for navigation and primary actions. Specialist controls and help remain in English. Under Windows integration, opt in to Explorer conversion and Ctrl+Alt+D or Ctrl+Alt+M. The optional Chromium extension in the release folder collects links and copies them for pasting into Downverse. It is separate from the app and is not installed automatically.
- **Help** can verify local media by decoding, export anonymous diagnostics, restore bundled tools, check a release against a trusted SHA-256, and export or restore preferences. Only restore trusted preferences. Backups exclude the queue, history and rules. Automatic recovery uses the previous profile snapshot if the latest one is unreadable. History retention affects dated completed records. Media and existing backups are kept.

## Windows editions

The main Downverse.exe is the full offline edition. The offline archive includes the same executable. Portable includes a Downverse.portable marker and offers the speech model on demand. Extract archives before opening. The small x64 setup installs per user, reuses a complete shared runtime, or retrieves media tools from upstream and verifies their hashes. Installation and repair may require internet access. Setup creates optional desktop and Start shortcuts. Uninstall keeps shared runtime files, the maintenance utility, preferences and media. The browser helper is optional. Extract its ZIP, then use Load unpacked for the extension folder in a compatible Chromium browser. Its list persists for the browser session until cleared.

## Quick controls

- **Quick setup** chooses a theme, destination, tray behavior, notifications and smart previews. Use the button in the top bar or run it from Settings. The sidebar collapses automatically at narrower widths.
- **Smart paste** requests metadata from the linked sites after a brief pause for batches of up to 12 links. The preview includes artwork and size estimates when available. Disable it in Settings or select Private before pasting. Clipboard monitoring is off by default. When enabled, it only fills an empty Downloads box while Downverse has focus and Private is off.
- Set your preferred format and quality on each tab. Select **Also save MP3** (or your other chosen format) to create video and audio jobs together. Downverse serializes jobs from the same source. **Preview & select** can override output format per link and filter playlist items. **Done** applies the selections.
- Expand **Queue** or press Ctrl+F to search and filter by status. **Retry failed** retries matching failed jobs. Successful playlist entries are archived in that job’s temporary workspace, so retries can skip them. Removing the job clears the archive. The app checks new media with FFprobe before marking output complete. This validates readable streams, without decoding every frame.
- In Settings, **Bandwidth schedule** can lower the speed limit for jobs starting or resuming within a daily window, including overnight. The batch shortcut can be Ctrl+Enter or Ctrl+D. Taskbar preview buttons control pause/resume, folder access and compact view.
- Run Downverse.exe with --portable or place a blank Downverse.portable file beside it to store settings, library and bundled tools under DriftData beside the executable. Configure the output folder separately. Portable mode uses a separate profile.

## Editor

Open or drop a local video. Drag either end of the waveform to set the in and out points. Click inside the waveform to seek and use Play / pause to review the source. When no clips have been added, Export uses the current selection. For multiple clips, press Add clip after positioning each range. Undo clip removes the last saved range.

Crop uses left, top, right and bottom margins in pixels. Rotation is clockwise. Set even output dimensions such as 1280x720 or leave blank. The target size is an approximate bitrate goal per exported file. Add videos to merge appends full videos after one selected starting clip. Subtitle preview and embedding support SRT and WebVTT from the original timeline. Captions are trimmed and retimed per clip. The player shows the source. Visual adjustments apply on export. Windows playback depends on installed codecs.

Editor exports create H.264 MP4 files using the CPU. Select the export destination in the editor or in Downloads. Export runs in the normal queue and preserves originals.

## Library

Use grid or list view, search titles, channels, extensions or dates, and star favorites. Use the row menu to assign a collection or remove a library record while keeping its file. Each saved file has its own record. The dashboard totals files and storage and reports missing paths. Drag a thumbnail to another application to copy its file. Use Refresh to recheck disk state. A migrated 2.0 entry can only show the last path recorded by that version.

## Downloads

1. Paste one or more HTTP or HTTPS links in Downloads, import a .txt file or drop it into the window. Ctrl+L selects the input. Lines beginning with # are comments. Downverse recognizes links in pasted text and common duplicate YouTube link forms.
2. Choose Video or Audio, a format and a quality. Quality is a maximum height when known. The requested audio bitrate applies when encoding. Presets includes MP4 1080p, MKV 4K, MP3 320 kbps and your saved combinations.
3. **Preview & select** is optional. Use its source dropdown to inspect links in a batch. The available title, channel, artwork, duration, resolution, codecs, frame rate, tracks and size estimates depend on the site. Choose a particular video stream to override the resolution preset. Leave audio tracks unchecked for automatic selection. Use MKV for multiple audio tracks. The Audio tab extracts a single track. A tilde marks an estimated size.
4. Paste a playlist link and click **Download playlist** to save all available videos, starting from the beginning. Downverse recognizes YouTube list links, including watch and short links with a list parameter, and common playlist URLs. Ordinary video links can share the batch. Turn the playlist switch off for just the linked video or first item. For unrecognized playlists, turn it on manually. Use **Preview & select** or a range like 1,3,5-8 under **Trim & more options** for a subset.
5. Choose a destination and press **Download** or Ctrl+Enter. New jobs retain their settings while you configure the next batch. New profiles use Downloads/Downverse unless an earlier download folder exists.

**Trim & more options** includes time ranges, chapter splitting, subtitle language codes, automatic captions, thumbnail-only JPG downloads, sidecar artwork, metadata, language preference, folder categories, filename order, loudness normalization and speed limits. Use seconds or hh:mm:ss for clip times. A selected chapter overrides a custom trim. A source must provide chapters, subtitles or artwork for those features. Some servers transfer more data than just the selected clip. Clipping may require encoding.

## Converter

Choose **Add files** or drop local media into Downverse. Choose the output format, quality and destination. Preview lists embedded streams and chapters. Conversion creates new files and keeps originals. Original uses stream copying when possible, so cuts can depend on keyframes. Choose MP4 for more precise local video cuts. Output quality cannot exceed the source. For fixed-rate audio choose a lossy format and target rate.

For MP4 and MKV video encoding, Auto tries NVIDIA NVENC, Intel Quick Sync and AMD AMF before the CPU encoder for the selected codec. Choose CPU to bypass hardware detection. WebM uses VP9 on the CPU. Normalization targets −16 LUFS. Chapter splitting in Converter produces individual files. For normalized chapters, use Converter. Playlist, subtitle and online naming options apply to downloads. Local folder organization supports format and year.

## Queue controls

- Drag a row to reorder waiting jobs. Select the information icon for errors, suggestions, priority, a per-job speed limit or a shortcut to reuse the input. Speed changes take effect on the next start. A running job can be paused and resumed.
- Pausing stops the active tool. On resume, yt-dlp reuses partial data when the server permits it. Conversions can restart. Removing a row clears that job's temporary workspace and keeps completed output.
- **Schedule** sets a local start time for the next batch. Keep Downverse running, including while minimized. Downverse cannot wake the PC. Unfinished ordinary jobs reopen paused unless automatic resume is enabled. Future scheduled jobs can start if Downverse is reopened before the selected time.
- The footer shows the recent transfer rate, job progress, known size and estimated time for active transfers. Sizes and times may reset between audio and video streams or playlist items. Queue progress weights jobs by known bytes and estimates unknown weights from the known jobs.
- The queue menu exports nonprivate online jobs to JSON. Imported jobs are paused and use your current output folder. Queue exports can include sensitive links. Only import files you trust.
- **Library** stores completed nonprivate jobs, including each playlist and conversion output. Removing queue rows leaves library entries intact.
- The compact button beside Open folder shows a floating progress window. Minimizing keeps Downverse on the Windows taskbar and downloads continue. Click the taskbar button to restore the window. To hide the taskbar button when minimized, clear **Settings → Appearance & behavior → Keep on taskbar when minimized**. Double-click the system tray icon to restore the window in that mode. Closing Downverse stops active jobs.
- **After queue** can sleep or shut down the PC once all queued jobs succeed. This is off by default. The selection lasts for one completion or until Downverse exits. A 60-second countdown lets you cancel.

## Settings and privacy

Select System, Light, Dark, AMOLED or Frosted glass and choose an accent color. Set the simultaneous-job ceiling from 1 to 6. Adaptive mode changes how many jobs can run as measured throughput changes and adjusts fragment concurrency when launching each job. Local conversions run one at a time. Temporary network errors are retried with increasing delays.

Settings and normal queue/history records are in %LocalAppData%\Drift\downverse-library.json and the previous snapshot downverse-library.json.bak. Records include source URLs and file paths. **Private** excludes new jobs from saved queue, history and exports. They still appear in memory during the session. Output files, temporary data, operating system records and network activity are separate. A private job cannot be resumed after closing the app. Preview metadata is cached in memory for 15 minutes for ordinary jobs.

Update checks are optional. The manual button checks and stages available tool updates. The startup option repeats this on launch. Updates go into Downverse's own folder and take effect after a restart. No system installations are modified. The update service uses the [yt-dlp releases](https://github.com/yt-dlp/yt-dlp/releases), [Windows FFmpeg builds](https://github.com/yt-dlp/FFmpeg-Builds/releases) and [Node.js distribution](https://nodejs.org/dist/). Updates are checked against published SHA-256 values. The app skips an update if it cannot verify the file.

Use media you have permission to save. Site support and available formats vary. Downverse does not import browser cookies. If an output format is unavailable, try Best available and automatic tracks, or use MKV. For errors, check the link, disk space, output permissions and tool versions.

## Builds and rollback

Downverse.exe is the full standalone release. The optional build\Downverse-Lite.exe uses tools from an existing Downverse runtime, the application directory, C:\ytdlp or PATH. The Lite package includes a per-user installer script. Close the main app before running another edition.

Automatic tool updates do not download new versions of Downverse itself. The optional app updater requires a repository and a pinned public key. This local build ships without those settings. To apply a new build locally, close Downverse and run .\apply-release.ps1 from the project folder. The script builds a staged executable and saves the previous one as build\previous-build.bak. Run .\apply-release.ps1 -Rollback with Downverse closed to swap the previous binary back. This does not revert media or library data.

## Project and verification

The local build embeds the executable tools on this computer for personal use. Check the upstream licenses and redistribution requirements before sharing a build. Close Downverse before rebuilding. In PowerShell from the project folder, use these commands.

~~~powershell
 .\build.ps1 -Offline
 .\installer\build-setup.ps1
 .\build.ps1 -Test -Bundled
python tests\run.py
python tests\playback.py
node tests\extension.js
~~~

The offline build expects build\ggml-tiny.bin from https://huggingface.co/ggerganov/whisper.cpp/blob/main/ggml-tiny.bin and verifies its published SHA-256. Omit -Offline for a smaller build. The build uses the Windows .NET Framework C# compiler. vendor\prepare.ps1 fetches the pinned Html Agility Pack and WebView2 NuGet packages if missing and checks SHA-256 before extracting the runtime files. The browser test uses a local sample page with synthetic video and a hidden WebView2 control. Packaging searches PATH for the four tool executables. The integration tests serve silent sample clips on loopback, run the app controls, verify outputs with FFprobe and render window previews under build. The tests do not perform live updates, sleep or shut down the computer.
