# Publishing Downverse

## Repository contents

Use the contents of the Downverse source ZIP as a new repository or use the project folder with its supplied .gitignore. The source ZIP includes the build scripts, documentation, tests, browser helper, brand files, and dependency notices. The Windows application, media tools, model, local logs and private data stay out of Git. The Windows workflow compiles the Lite app and test harness and checks the browser helper.

The project owner has not chosen a public source license. Review the included license notices before publishing. The binaries and the source project have different distribution considerations. The supplied notices are incomplete for public binary redistribution. Verify the licenses, provide corresponding sources and include all required notices for the exact dependencies and binaries you ship. See [source information](../release/Source-Information.txt). Keep local binaries private until that review is complete.

## Windows builds

Use PowerShell 7 and Windows x64 with .NET Framework 4.8. Run these commands from the source root. The Lite build needs internet on the first build to fetch pinned DLL packages.

~~~powershell
./build.ps1 -Lite
./build.ps1 -Test
./build/Test.exe
node tests/extension.js
~~~

For the bundled build, supply yt-dlp.exe, ffmpeg.exe, ffprobe.exe and node.exe on PATH. Use FFmpeg with the whisper filter for transcription. Put the official [Whisper Tiny model](https://huggingface.co/ggerganov/whisper.cpp/blob/main/ggml-tiny.bin) in build/ggml-tiny.bin. The compiler script checks its SHA-256. Run the following for the full tests and packages. The guide uses ReportLab and pypdf. Packaging requires Python 3.11+.

~~~powershell
./build.ps1 -Test -Bundled
python tests/playback.py
python tests/run.py
./installer/build-setup.ps1
./build.ps1 -Stage
Copy-Item -LiteralPath ./build/Downverse-10.0.exe -Destination ./build/Portable-10.0.exe
./build.ps1 -Offline
python installer/guide.py
python installer/package.py
~~~

The local speech test runs when build/test-speech.wav and the verified model are present. A synthetic clip containing the English word “welcome” can be used as that fixture. The browser tests use WebView2 and loopback video. A missing page and a missing playlist item exercise failure and recovery paths.

## Optional release channel

The app ships with automatic application updates disabled. The optional full-build updater reads publish/repository.txt and publish/public.xml beside the app. Only enable a release channel you control.

1. Choose a public GitHub repository. Save its owner/repository identifier, with no URL prefix, in publish/repository.txt.
2. Keep a dedicated private RSA signing key in PEM format outside the project. In PowerShell 7 run ./publish/Sign-Release.ps1 -PrivateKeyPath followed by the local key path. This creates the pinned public key and a signed manifest for the full executable. No key is included with this source.
3. Supply the two public configuration files in a publish subfolder next to the initial full executable through a trusted installation channel. They are deliberately excluded from Git and the default ZIP. Distribute only the public XML and repository name. Never distribute a private key.
4. Use a GitHub Release for the exact Downverse.exe, downverse.txt and downverse.sig. For the next release increment the four-part Windows file version, rebuild and sign with the same key. Provide the required distribution materials and submit the final assets together.

At startup, an opted-in app verifies the manifest signature, checks that the version is newer and verifies the downloaded executable hash and version before replacement. The preceding binary is kept as Downverse.exe.bak. Close Downverse before restoring it. Release verification is separate from Windows Authenticode. The offline build has no Authenticode signature.
