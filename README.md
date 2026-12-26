# PartySoundboard

Press a key and the same sound plays on every friend's PC at once, also while you are in a game.
**Tab** works right away; up to ten more keys can have their own sounds.
A small Windows app: one file, no installer, no account. (It used to be called TabSound.)

![The Room page: who is in the room, your Tab sound, recent plays and sounds from friends](docs/screenshot.png)

![The Sounds page: Tab and ten more keys](docs/sounds.png) ![The Settings page, with six colour pairs](docs/settings.png)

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
- The bar on the left opens the pages **Room**, **Sounds** and **Settings**. The switch at its foot (**Live**) turns
  all keys off and on, for example while you type in a game's chat.
- The **Room** page shows how many are in the room and how they are connected (directly or through the relay, with the
  delay: how long a message takes there and back), how many times everyone has pressed a key in this match and in total
  since opening PartySoundboard, and what was played lately. Hold the mouse over a picture to see it larger.
- A friend who is connected **via relay** has a small **?** next to that. Hold the mouse over it to see why, and what helps;
  click it to try a direct connection again.
- Turn on **Closing hides it in the tray** in Settings to keep it going without the window. Click its icon next to the
  clock to open it again; right-click it to quit.
- Settings also has six colour pairs, from Blurple to Mono. The window is black, for OLED screens too, and as
  large as the scale that Windows is set to, with text as sharp at 150% as at 100%.
- If it does nothing in a game that runs as administrator, start PartySoundboard as administrator too.

### The room code

Every room gets its own random code of twelve letters and digits, far too many to guess. It shows as dots, so it doesn't
get into a stream or a screenshot; click it to see it. **Copy** works either way.

The code stays the same until you change it. If someone has it who shouldn't, click ↺ next to it twice: you get a new
room with a new code, and send that to the friends who should come along. Whoever only has the old code can't follow.
Friends who are still in the old room have to leave it and join with the new code.

### Matches and totals

On the Room page, **New match** sets everyone's **Match** counter back to 0. **Total** goes on. Click **Set a hotkey** next to
it to do the same with a key while you are in a game; like the other keys, it works while **Live** is on.

**Reset total** sets both counters of everyone back to 0, for a new evening for example. It asks for a second click, because
the old numbers can't be brought back.

**Past matches**, on the card with the recent plays, lists how each match ended: when, and how many everyone who was in the
room then had, the most first. Resetting the total adds a line with the totals as well. Hold the mouse over a line to see
everyone. A match nobody pressed in, or of less than five seconds, isn't listed. Each PC notes this down for itself while it
is in the room and keeps the last 200 lines in `history.txt` next to the program; delete that file to start over.

Only whoever made the room sees the buttons for a reset. While they aren't in the room, everyone does, also in rooms made before
v2.6; they show up about ten seconds after you come in. If their PC crashed, that can take a minute, and up to
eleven when they were connected through the relay. Friends the relay can't reach at that moment hear of a new match later. Before the first new match, the counter starts when you come in. Friends with an older version are
counted too, but don't see it; with v2.6 they see **Match**, and their **Total** isn't reset.

### Your sounds

Open **Sounds**. **Tab** is the first row and comes with a short "scoreboard doesn't matter" clip; ten more keys can be
added below it:

1. Click **Add a key** (or **Set key** in a row) and press one: Ctrl, Shift or Alt together with another key, or F1 to
   F12 or a number pad key alone. (Shift with a letter or digit also plays when you type a capital, like in a chat.)
2. Click **Choose a sound...**, or drop files onto the page. Or make one: see below.

▶ plays it only for you, the bin empties the row, and ↺ gives Tab its default clip back. Changes are saved right away.
The page works with the keyboard too: the Tab key goes from button to button, row by row (it plays nothing in
PartySoundboard itself), and Esc stops waiting for a key.

Almost any sound file works, like mp3, wav, ogg (also voice messages), m4a, flac or wma, and the sound of a video like mp4. Up
to about two minutes fit. Whatever friends couldn't play is converted to mp3 or wav on your PC. A copy is kept in the `sounds`
folder next to the program, so the original can be moved or deleted.

To **record a sound**, click **Record** on the Sounds page, speak into your microphone and click **Stop** (Esc throws it
away). The quiet at both ends is cut off, and the recording goes into the first free row, which then waits for its key. It
can be up to two minutes long (it is thrown away if you leave the page or hide the window before you stop) and uses the microphone that is the default in Windows. Like every sound on a key, friends
in your room are offered it.

### Your picture

In **Settings**, click the round picture next to your name and choose a photo, a **GIF** or a **video**. Drag and zoom until the
circle shows what you like, then click **Use it**. Friends in your room see it instead of your first letter. Click the picture again
to change or remove it.

GIFs and videos play while you choose. Under **Part**, drag the bright piece of the line, or its ends, to say which seconds
are used: up to 20. With the arrow keys it moves by half a second (with Shift only its end, with Ctrl only its beginning).
Videos of any size work if Windows can play them, such as mp4, mov, mkv, avi, wmv and webm. Their sound isn't used. If Windows can't
play one, PartySoundboard says which kind it is: some iPhone videos (HEVC) need the *HEVC Video Extensions* from the Microsoft Store.

A GIF or a video moves for friends too. A GIF can have up to 100 MB; friends get a small copy, up to 255 frames long: for a
video that is 25 frames a second for ten seconds, and half as many for twenty. That goes directly from your PC to theirs, never through the relay, so friends who are connected through the
relay see it standing still. It is sent slowly enough not to disturb a game: a large one can take half a minute for each friend. To
leave your PC to the game, pictures move only while PartySoundboard is the window in front or the mouse is on one, and never if
animations are turned off in Windows.

Hold the mouse over a picture, also your own at the bottom left, to see it larger. Friends with v2.6 or older see
it standing still. A picture you chose before v2.7 looks a little blurry when it is large: choose it again to make it sharp.

The first time a friend has a picture, PartySoundboard asks whether to **show friends' pictures**. If you accept, theirs and
later ones load by themselves; the switch in Settings turns them all off. Friends with an older version see letters.

### Sounds from friends

When a friend puts a new sound on a key, also on Tab, the **Sounds from friends** card on the Room page asks whether you
want it. **Accept** fetches it once; from then on their key plays it on your PC. **No** keeps it away, and **Ask again**
on the Sounds page brings the question back. No sound is fetched before you accept it; until then their Tab plays your own Tab sound. The friend has to be in
the room while you fetch it. Only share sounds you are allowed to share.

### Updates

PartySoundboard asks GitHub for a newer version when it starts, and every 12 hours. If there is one, a dot shows on
**Settings** in the bar, and the button there turns into **Update to v...**. One click downloads it, checks it against GitHub's checksum, swaps the program
and starts it again. The version before stays next to it as `PartySoundboard.old.exe` until the new one has run for a few
seconds. Your name, room, keys, sounds and other settings stay. Nothing is installed without that click.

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

- Everyone in a room has the same key. Someone with a changed copy of the app could therefore pretend to be another
  friend, put friends out of the room for a moment, or listen without being listed. Only share the code with people you
  trust, and get a new one if it got out.
- A friend's PC can make yours play a sound you picked or accepted, at your volume, a few times a second at most.
  There is no chat, and the only commands are to start a new match or reset the totals, which set counters to 0. The app
  shows those buttons only as described above, but a changed copy of the app could send it anyway.
- The microphone is open only between **Record** and **Stop**, at most two minutes, and never while the Sounds page is
  closed. The recording is kept in the `sounds` folder; friends are offered it once it is in a row.
- Friends' pictures are fetched only after you said yes to them once; after that, new ones come without asking. They
  are never opened as image files: a picture is plain pixels, 192 by 192 (96 by 96 from older versions), or for one that moves
  up to 255 of those in 255 colours, packed like in a zip file to at most 10 MB. What doesn't have exactly that shape is thrown
  away. Of your own photo, GIF or video, only the part in the circle is sent, without the sound, place, date or anything else the file says.
  Friends who get it can keep it.
- Sounds from friends are fetched only after you accept them. They have to be exactly the file that was announced, no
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
  press and each new match costs one, and so does every nine minutes to say you are still there. Joining (one more there,
  to measure the delay), greeting someone who joins, changing your sounds or picture and sending or fetching one cost
  about one each. (GIFs themselves cost none: they don't go through the relay.) When they are used up, PartySoundboard says
  when the relay is back and goes on by itself; direct friends aren't affected.
- Google's and Cloudflare's public STUN servers are asked for the internet address of your PC, every 20 seconds while
  you are in a room, unless you hide it. That also keeps your router open for friends who come in later.
- Messages and files are encrypted (AES-256, with HMAC-SHA256) with keys made from the room code. Anyone who has the
  code can join, so treat it like a password. Nobody outside this project has reviewed the encryption.
- To look for updates, it asks GitHub, which then sees your internet address. Nothing else is sent.
- Your settings are in `PartySoundboard.ini` next to the program (or in `%APPDATA%\PartySoundboard` if that folder can't be
  written to). Don't share that file.

## Build it yourself

Double-click [`src/build.bat`](src/build.bat). It uses the C# compiler that comes with Windows; nothing needs
to be installed. The result is `src/PartySoundboard.exe`.

`src/test.bat` builds and runs the checks. They stay on your PC; `test.bat online` also tries the real relay and
GitHub, and `test.bat pictures` saves how the window looks at every scale. `PartySoundboard.exe --scale 1.5` opens it at
150%, whatever Windows is set to.

On GitHub, the version comes from the release's tag (like `v2.0`); otherwise from `src/version.txt`.

| File | What is in it |
| --- | --- |
| `MainWindow.cs` | the window with its pages, the settings, the start |
| `SoundsWindow.cs` | the Sounds page |
| `Look.cs` | the size of everything, the text, the colours and colour pairs, the dark window frame, and the buttons, switches, cards and fields it draws |
| `Dashboard.cs` | the numbers, recent plays and pictures of the Room page |
| `History.cs` | how past matches ended |
| `Picture.cs` | the pictures of people: cutting your own, keeping friends' |
| `Film.cs` | playing a GIF or a video while your picture is cut out of it |
| `Keys.cs` | noticing the keys |
| `Sounds.cs` | sound files, playing them, and recording |
| `Convert.cs`, `Vorbis.cs` | turning other files into mp3 or wav |
| `Net.cs` | rooms, encryption, connections |
| `Sharing.cs` | sending sound files and pictures to friends |
| `Pieces.cs` | sending GIFs directly from PC to PC |
| `Updater.cs` | updates |
| `Tests.cs`, `Tests2.cs` | the checks |
| `program-test.ps1` | the checks that start the real program: closing it, a shutdown, an update |

## License

[MIT](LICENSE), except for `src/sound.wav`: that clip comes from someone else's video, belongs to its creator and is
not covered by this license.
