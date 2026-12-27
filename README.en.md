# Clipeo

[Español](README.md) · **English**

Saves the last seconds of your game to an `.mp4` with one key, like Medal, but using less in the background. For 64-bit Windows 10 and 11.

## Installation

Download [Clipeo-Instalador.exe](https://github.com/Frickyy/Clipeo/releases/latest/download/Clipeo-Instalador.exe) and open it. It does not ask for administrator rights. If Windows shows a blue warning, that is because it is not signed: **More info → Run anyway**. The same installer also carries [Vistazo](https://github.com/Frickyy/Vistazo/blob/main/README.en.md) and [Cortazo](https://github.com/Frickyy/Cortazo/blob/main/README.en.md), in case you want them, and if you already have an older version of any of them it offers to update it. Each one then shows up in Start and is uninstalled separately from **Settings → Apps**. If you are missing ffmpeg, which does the recording, it offers to install it.

### Without the installer

1. Open PowerShell and install ffmpeg, which records and encodes the video:

   ```powershell
   winget install Gyan.FFmpeg
   ```

2. Download `Clipeo.zip` from the [latest release](https://github.com/Frickyy/Clipeo/releases/latest) and unzip it into its own folder, for example `C:\Clipeo`.
3. Open `Clipeo.exe`. If Windows shows a blue warning, that is because the program is not signed: **More info → Run anyway**.

If Clipeo says it cannot find ffmpeg, copy `ffmpeg.exe` into the same folder as `Clipeo.exe`.

### Language

Clipeo starts in Spanish if your Windows is in Spanish, and in English otherwise. To change it, use **Language**, at the top right of the window, and press **Apply changes**. New clips get folders and names in that language; the ones you already have stay where they are.

### If it says “Recording on the CPU”

Clipeo encodes with the graphics card if it is NVIDIA or AMD, and that costs almost nothing. On a laptop with two cards, one NVIDIA is enough. If there is none, or it cannot do it, it still records with the CPU, always in H.264, but uses more than one core. Hover over that text to see why.

- **NVIDIA RTX and GTX 16:** update the driver. ffmpeg 9.1 needs 610 or newer.
- **NVIDIA GTX 900 and 1000:** their last driver is 580, so they need an older ffmpeg:

  ```powershell
  winget uninstall Gyan.FFmpeg
  winget install Gyan.FFmpeg --version 8.1.1
  ```

### Updating

In the menu of the icon next to the clock, **Check for updates** tells you if there is a new version and opens the download page. Clipeo never checks on its own and does not go online for anything else.

If you used the installer, open the new one: it asks for permission, closes Clipeo, replaces it and keeps your settings. With the `.zip`:

1. In the same menu, choose **Exit**.
2. Unzip the new `Clipeo.zip` over your folder and accept replacing the files. Your settings (`clipeo.ini`) and your voice (`huella.txt`) are not in the zip, so they are kept.
3. Open `Clipeo.exe`.

### Uninstalling

In the window, turn off **Start with Windows** and the automatic clips of both games, and press **Apply changes**: that way Clipeo removes its file from CS2 and turns Rocket League's events off again. Then, if you used the installer, uninstall it from **Settings → Apps**. If not, choose **Exit** in the icon menu and delete the program folder. Your clips stay in theirs.

## Use

Clipeo sits next to the Windows clock. Press **F8** to save a clip; if another program already uses that key, it picks another one the first time and shows it in the window.

**View last clip**, in the window and in the icon menu, opens it with the player you use in Windows.

You can set:

- the seconds to go back, the resolution, FPS, Mbps and codec;
- the audio output and the microphone, each with its own volume in the clips (0 to 200 %, without changing the Windows one);
- the hotkey, the clips folder and starting with Windows.

In **Auto clips and voice** you choose what gets saved on its own: the plays of each game, with their seconds, and the phrases.

Clips go to one folder per game, and desktop ones to `Desktop`. Leave the codec on **H.264**: it plays on any PC. HEVC only looks better at low Mbps (12 or less at 1080p 60 FPS), and Windows may ask for a paid extension to play it. The exception is displays wider than 4096 pixels: H.264 records them scaled down to 4096, HEVC in full.

If the chosen folder cannot be used (disk full or disconnected, no permission), the clip goes to `Videos\Clipeo` and a notice says why. When the icon next to the clock is grey, Clipeo is not recording.

## Automatic clips in Counter-Strike 2

It saves aces, 4Ks, 3Ks, clutches, one taps and knife or Zeus kills on its own, each play in its folder. You choose which ones, and how many seconds to add before and after.

- Each clip shows all your kills of the round, from first to last. Clutch clips run until the end of the round. One clip is saved per round.
- A clutch with 3 or more kills in the round goes to `Clutch 3K`, `Clutch 4K` or `Clutch Ace`; the rest go to `Clutch`.
- The clip name counts one taps and kills: `One Tap x2 3K` is 3 kills, 2 of them one taps. With an ace, 4K or 3K it looks like this: `Ace + One Tap x2`.
- If CS2 was open the first time you use Clipeo, restart it once.
- Kills arrive through Game State Integration, Valve's official system. Clipeo does not read the game's memory or modify it; it only adds a configuration file to its `cfg` folder.
- Clutches are detected by reading on the picture how many players are alive. It is tested at 1920×1080 with the scoreboard in its normal place, and does not work in casual mode.
- It makes no automatic clips in warmup, deathmatch, arms race or workshop maps.
- With CS2 open it keeps about 180 seconds in memory so that whole rounds fit. At 30 Mbps that uses around 900 MB of RAM; less with fewer Mbps.

## Automatic clips in Rocket League

It saves your plays from online matches. It is off by default: turn it on in the window, where you choose which plays and how many seconds to add before and after.

| Play | What it saves | Folder |
| --- | --- | --- |
| Goal | all your goals | `Goals` |
| Hat-trick | your third goal of the match | `Goals` |
| Overtime | your goal that decides the match in overtime | `Goals` |
| Assist | your pass that ends in a teammate's goal | `Assists` |
| Save | all your saves | `Saves` |
| Epic save | the one that stops a ball that was going in | `Saves` |
| Demolition | when you demolish an opponent | `Demolitions` |

Goal, Hat-trick, Overtime and Epic save are selected by default: the others can happen many times per match. Two plays almost in a row go together in one clip.

- Events arrive through the [Stats API](https://www.rocketleague.com/en/developer/stats-api), the game's official system, only inside your PC. It is off by default: Clipeo turns it on by changing `PacketSendRate` from 0 to 1 in `Documents\My Games\Rocket League\TAGame\Config\TAStatsAPI.ini`. When you turn the feature off, it sets it back to 0.
- If the game was open when you turned it on, restart it once.
- The folders are inside `Rocket League`. It saves no clips in training, against bots or during goal replays.

## Voice clips

Saves a clip when you say a phrase, just like the key. It is off by default: turn it on in the window, where you choose which phrases work: “Clip that”, “Clip it”, “Clip”, “Clipeo” or “Save clip”.

- It needs Windows' own speech recognition in English. If your Windows only has the Spanish one, the phrases stay in Spanish even with Clipeo in English. It works offline and does not store what it hears.
- It uses the microphone chosen in Clipeo, even if you do not record it in the clips, and only listens while it is recording.
- Say the phrase alone, with a pause before and after. Inside a sentence it does not count.
- “Clip” is the easiest to mix up with other words, like “click”. If it saves too many clips, turn it off.
- **Only my voice** ignores everyone else. The first time it asks you to say each phrase three times; **Teach** repeats it, for example if you change microphones or the phrases change language.
- It is not infallible: with a lot of noise it may not recognise you, and a very similar voice may get through. Do not use it as a security measure.
- Your voice print is stored in `huella.txt`, next to the program. It is numbers, not recordings. Do not share it; to remove it, delete that file.

The model that compares voices, `voz.onnx`, is ResNet34-LM by [WeSpeaker](https://github.com/wenet-e2e/wespeaker), trained on VoxCeleb and converted by [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx). It has to be in the same folder as `Clipeo.exe`.

## Donate

Clipeo is free. If you find it useful, you can support it on [Cafecito](https://cafecito.app/Fricky) or [Ko-fi](https://ko-fi.com/Frickyy).

## Building

Nothing to install, it uses the compiler that comes with Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\compilar.ps1
```

`instalador\armar.ps1` builds the installers of the three programs with [Inno Setup 6](https://jrsoftware.org/isinfo.php).

`comparar.ps1` measures what Clipeo and Medal use at the same time.

## License

Clipeo's code is free, under the [MIT](LICENSE) license. The `voz.onnx` model is not covered by it: it belongs to WeSpeaker, which publishes it under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
