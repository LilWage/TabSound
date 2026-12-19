# PartySoundboard

Press a key and the same sound plays on every friend's PC at once, also while you are in a game.
**Tab** works right away; up to ten more keys can have their own sounds.
A small Windows app: one file, no installer, no account. (It used to be called TabSound.)

![The PartySoundboard window](docs/screenshot.png) ![The window for the sounds](docs/sounds.png)

## Start

1. Download `PartySoundboard.zip` from **Releases**, unzip it anywhere and open `PartySoundboard.exe`.
   Windows may say it "protected your PC", because the program isn't signed: click **More info**, then
   **Run anyway**. Or [build it yourself](#build-it-yourself).
2. If Windows Firewall asks, allow **Private networks**.
3. Type your name.
4. One person clicks **Create a room** and sends the code to the others, who paste it and click **Join**.
   From then on PartySoundboard goes back to that room by itself.

## Use

- **Tab** plays the sound for everyone. The game still gets the key.
- Alt+Tab, Shift+Tab (Steam overlay), Ctrl+Tab, Win+Tab and keys pressed inside PartySoundboard itself don't count.
- Only one sound plays at a time: a new one takes over from the one before.
- **In the room** shows who is in, how they are connected, and how many times everyone has pressed a key since
  opening PartySoundboard.
- Turn on **Closing hides it in the tray** to keep it going without the window. Click its icon next to the
  clock to open it again; right-click it to quit.
- If it does nothing in a game that runs as administrator, start PartySoundboard as administrator too.

### Your sounds

Click **Sounds...**. **Tab** is the first row and comes with a short "scoreboard doesn't matter" clip; ten more keys can be
added below it:

1. Click **Set key** and press one: Ctrl, Shift or Alt together with another key, or F1 to F12 or a number pad key alone.
   (Shift with a letter or digit also plays when you type a capital, like in a chat.)
2. Click **Choose a sound...**, or drop files onto the window.

▶ plays it only for you, ✕ empties the row (or gives Tab its default clip back). Changes are saved right away.
The window works with the keyboard too: in it, the Tab key goes from button to button, row by row (it plays nothing
there), and Esc closes it.

Almost any sound file works, like mp3, wav, ogg (also voice messages), m4a, flac or wma, and the sound of a video like mp4. Up
to about two minutes fit. Whatever friends couldn't play is converted to mp3 or wav on your PC. A copy is kept in the `sounds`
folder next to the program, so the original can be moved or deleted.

### Sounds from friends

When a friend puts a new sound on a key, also on Tab, the bottom of the window asks whether you want it. **Accept** fetches it
once; from then on their key plays it on your PC. **No** keeps it away, and **Ask again about refused ones** brings the
question back. Nothing is fetched before you accept; until then their Tab plays your own Tab sound. The friend has to be in
the room while you fetch it. Only share sounds you are allowed to share.

### Updates

PartySoundboard asks GitHub for a newer version when it starts, and every 12 hours. If there is one, the button in the
corner turns into **Update to v...**. One click downloads it, checks it against GitHub's checksum, swaps the program
and starts it again. Your name, room, keys, sounds and other settings stay. Nothing is installed without that click.

To move on from TabSound, download `PartySoundboard.zip` once and put `PartySoundboard.exe` into the old folder: name, room
and Tab sound stay. Friends who still have TabSound can be in the same room, but they only
hear Tab, with their own sound, and none of the other keys.

## Is it a keylogger?

No. To notice your keys during a game, it asks Windows for key presses (Raw Input), and Windows then reports every
key. PartySoundboard looks only for Tab and the keys you set, and for whether Shift, Ctrl, Alt or the Windows key is
held, and drops every other key at once. No key is ever sent, and only the ones you set are saved, as settings.

You can check that: in [`src/Keys.cs`](src/Keys.cs) `RawKeys` receives the keys and `Trigger` decides; in
[`src/Net.cs`](src/Net.cs) `Net.Play` makes the message that is sent.

## Privacy and safety

- A friend's PC can make yours play a sound you picked or accepted, at your volume, a few times a second at most.
  There is no chat and there are no commands.
- Files from friends are fetched only after you accept them. They have to be exactly the file that was announced, no
  larger than 1.9 MB, and an mp3 or wav file on the inside too; anything else is thrown away. They are only ever
  played, never opened as a program. Still, accept sounds only from people you trust.
- PCs connect to each other directly (UDP). Friends in your room can therefore see your internet address.
  **Hide my internet address** sends everything through a relay instead. You can switch it at any time without
  leaving the room. Friends you were already connected to directly may still know your address.
- The relay is [ntfy.sh](https://ntfy.sh), a free public service. It introduces friends to each other, carries
  sound files, and passes key presses on to anyone whose router blocks direct connections, about half a second to a second
  later. It sees your internet address, when something was sent and how large it was, but not what. It deletes files after
  three hours.
- The relay takes 250 messages a day from each internet connection. While a friend is connected through it, each
  press costs one, and so does every nine minutes to say you are still there. Joining, greeting someone who joins, changing
  your sounds and sending or accepting one cost about one each. When they are used up, PartySoundboard says when the relay
  is back and goes on by itself; direct friends aren't affected.
- Google's and Cloudflare's public STUN servers are asked for the internet address of your PC, unless you
  hide it.
- Messages and files are encrypted (AES-256, with HMAC-SHA256) with keys made from the room code. Anyone who has the
  code can join, so treat it like a password. Nobody outside this project has reviewed the encryption.
- To look for updates, it asks GitHub, which then sees your internet address. Nothing else is sent.
- Your settings are in `PartySoundboard.ini` next to the program (or in `%APPDATA%\PartySoundboard` if that folder can't be
  written to). Don't share that file.

## Build it yourself

Double-click [`src/build.bat`](src/build.bat). It uses the C# compiler that comes with Windows; nothing needs
to be installed. The result is `src/PartySoundboard.exe`.

`src/test.bat` builds and runs the checks. They stay on your PC; `test.bat online` also tries the real relay and
GitHub.

On GitHub, the version comes from the release's tag (like `v2.0`); otherwise from `src/version.txt`.

| File | What is in it |
| --- | --- |
| `MainWindow.cs` | the window, the settings, the start |
| `SoundsWindow.cs` | the window for the sounds |
| `Look.cs` | colours, the dark window frame, and the buttons, switches and text fields both windows draw |
| `Keys.cs` | noticing the keys |
| `Sounds.cs` | sound files and playing them |
| `Convert.cs`, `Vorbis.cs` | turning other files into mp3 or wav |
| `Net.cs` | rooms, encryption, connections |
| `Sharing.cs` | sending sound files to friends |
| `Updater.cs` | updates |
| `Tests.cs`, `Tests2.cs` | the checks |

## License

[MIT](LICENSE), except for `src/sound.wav`: that clip comes from someone else's video, belongs to its creator and is
not covered by this license.
