# TabSound

Press **Tab** and the same sound plays on every friend's PC at once, also while you are in a game.
A small Windows app: one file, no installer, no account.

![The TabSound window](docs/screenshot.png)

## Start

1. Download `TabSound.zip` from **Releases**, unzip it anywhere and open `TabSound.exe`.
   Windows may say it "protected your PC", because the program isn't signed: click **More info**, then
   **Run anyway**. Or [build it yourself](#build-it-yourself).
2. If Windows Firewall asks, allow **Private networks**.
3. Type your name.
4. One person clicks **Create a room** and sends the code to the others, who paste it and click **Join**.
   From then on TabSound goes back to that room by itself.

## Use

- **Tab** plays the sound for everyone. The game still gets the key.
- Alt+Tab, Shift+Tab (Steam overlay), Ctrl+Tab, Win+Tab and Tab inside TabSound itself don't count.
- **In the room** shows who is in, how they are connected, and how many times everyone has pressed it since
  opening TabSound.
- Tick **Closing hides it in the tray** to keep it going without the window. Click its icon next to the
  clock to open it again; right-click it to quit.
- If it does nothing in a game that runs as administrator, start TabSound as administrator too.

### Updates

TabSound asks GitHub for a newer version when it starts, and every 12 hours. If there is one, the button in the
corner turns into **Update to v...**. One click downloads it, checks it against GitHub's checksum, swaps
`TabSound.exe` and starts it again. Your name, room, sound and other settings stay. Nothing is installed without
that click. (Versions before v1.2 have no such button: download the new one once.)

### Your own sound

TabSound comes with a short "scoreboard doesn't matter" clip. To use something else, put `sound.mp3` or `sound.wav` next to
`TabSound.exe`, or pick a file with **Choose...**. Everyone plays their own copy, so everyone needs the same
file. Only share sounds you are allowed to share.

## Is it a keylogger?

No. To notice Tab during a game, it asks Windows for key presses (Raw Input), and Windows then reports every
key. TabSound looks only for Tab, and for whether Shift, Ctrl, Alt or the Windows key is held, and drops
every other key at once. No key is ever saved or sent.

You can check that in [`src/TabSound.cs`](src/TabSound.cs): `RawKeys` receives the keys, `Trigger` decides,
and `Net.Play` makes the message that is sent.

## Privacy and safety

- The only thing a friend's PC can make yours do is play the sound file you picked, at your volume, about
  twice a second at most. No files, chat or commands are ever received.
- PCs connect to each other directly (UDP). Friends in your room can therefore see your internet address.
  **Hide my internet address** sends everything through a relay instead. You can switch it at any time without
  leaving the room. Friends you were already connected to directly may still know your address.
- The relay is [ntfy.sh](https://ntfy.sh), a free public service. It introduces friends to each other, and
  carries the sound to anyone whose router blocks direct connections, about half a second to a second later.
  It sees your internet address and that something was sent, but not what. It takes 250 messages a day
  from each internet connection (one per press, and only while someone is connected through it). When they are
  used up, TabSound says when it is back and goes on by itself; direct friends aren't affected.
- Google's and Cloudflare's public STUN servers are asked for the internet address of your PC, unless you
  hide it.
- Messages are encrypted (AES-256, with HMAC-SHA256) with keys made from the room code. Anyone who has the
  code can join, so treat it like a password. Nobody outside this project has reviewed the encryption.
- To look for updates, it asks GitHub, which then sees your internet address. Nothing else is sent.
- Your settings are in `TabSound.ini` next to the program. Don't share that file.

## Build it yourself

Double-click [`src/build.bat`](src/build.bat). It uses the C# compiler that comes with Windows; nothing needs
to be installed. The result is `src/TabSound.exe`.

`src/test.bat` builds and runs the checks. They stay on your PC; `test.bat online` also tries the real relay and
GitHub.

On GitHub, the version comes from the release's tag (like `v1.2`); otherwise from `src/version.txt`.

## License

[MIT](LICENSE), except for `src/sound.wav`: that clip comes from someone else's video, belongs to its creator and is
not covered by this license.
