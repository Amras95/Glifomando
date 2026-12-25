# Glifomando

[Español](README.md) · **English**

**Turns the Xbox buttons on your screen into DualSense (PS5) ones.**

Playing with a DualSense but the game only shows Xbox buttons? This program looks at your screen,
recognises the Xbox buttons and draws the PlayStation ones on top. It does not modify the game.

> [!IMPORTANT]
> **.NET 10 Desktop Runtime (x64) is required.** It is free and made by Microsoft: **[Download .NET](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe)** ([official page](https://dotnet.microsoft.com/download/dotnet/10.0)).
> The program will not open without it. In return, it is under 1 MB.

> [!WARNING]
> **Not thoroughly tested with anti-cheat systems.** The program does not modify the game or give any advantage, but some anti-cheat could distrust it. **Close it before playing online** (pausing is not enough) and use it at your own risk.

![Before and after](docs/ejemplo.png)

| Xbox | DualSense |
|---|---|
| A / B / X / Y | ✕ / ○ / □ / △ |
| LB / RB | L1 / R1 |
| LT / RT | L2 / R2 |
| LS / RS | L3 / R3 |
| View / Menu | Create / Options |

## How to use it

1. Install the [.NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) if you do not have it.
2. Download `Glifomando.exe` from [Releases](https://github.com/Amras95/Glifomando/releases/latest).
3. Set your game to **borderless window** and run the program.

A triangle appears next to the clock: right-click it to pause, switch to white symbols or exit.
**Ctrl+Alt+P** also pauses it.

The program is shown in Spanish or English, depending on your Windows language.

Requires 64-bit Windows 10 (version 2004) or later.

## Sharing your screen or recording

Normally only you can see the symbols. To let others see them, right-click the triangle and turn on
**Visible when sharing the screen**. Then:

- **Discord:** share your **entire screen**, not just the game.
- **OBS:** use **Display Capture**, not "Game Capture" or "Window Capture".

Sharing the entire screen also shows your notifications and chats. On Windows 10 a yellow border may appear
around the game: Windows adds it. The option turns off when you exit; use `--compartir` to start with it on.

## Tested games

| Game | Status |
|---|---|
| *Silver Palace* | ✅ Works |
| *Disgaea PC* | ✅ Works |
| *BLEACH Rebirth of Souls* | 🟡 Partly: one user reports the buttons are replaced correctly, but it needs more testing. Uses Easy Anti-Cheat |

### Trying it in another game?

All help is welcome! We cannot test every game, so if you use it in another one, tell us how it goes by
[opening an issue](https://github.com/Amras95/Glifomando/issues/new), whether it works or not. We will try to fix any problems. It helps a lot to include:

- The name of the game and the Glifomando version.
- A screenshot taken with **Win + Print Screen** showing the buttons it does not change.
- If something crashes, the error message.

Issues are public: cover your player name or ID if it appears in the screenshot.

## Limitations

- Tuned with *Silver Palace* and *Disgaea PC* at 1920×1080. Some icons may not be recognised in other games.
- The D-pad and stick directions are left as they are, because they read the same on both controllers.
- It can mistake single letters or similar icons outside the game: pause it when you are not playing.
- The symbols do not show up in screenshots or recordings unless you turn on "Visible when sharing the screen".

## Building

With the .NET 10 SDK installed, double-click `compilar.bat`. The program ends up in `exe\Glifomando.exe`.

Options (their names are in Spanish):

```
Glifomando.exe --idioma en                    forces the language (es or en)
Glifomando.exe --monitor 2                    uses another monitor
Glifomando.exe --compartir                    starts visible when sharing the screen
Glifomando.exe --imagen input.png output.png  converts a saved screenshot
Glifomando.exe --parpadeo screenshot.png      measures how stable the icons are (add opaco if the menu is not see-through)
Glifomando.exe --prueba folder                checks the detector with generated scenes
```

## How it works

1. It captures the monitor (or just the game window, when visible for sharing) and splits it into regions of similar colour.
2. It keeps those shaped like a disc, a ring or a plate.
3. It compares the letter inside with templates of the whole alphabet, to rule out anything that is not a button.
4. It draws the symbol on a transparent window that lets clicks through.

## Support the project

If you found it useful, you can buy me a coffee: [☕ ko-fi.com/amrasmithandir95](https://ko-fi.com/amrasmithandir95)

---

Fan project, not affiliated with Microsoft, Xbox, Sony or PlayStation. Made with help from Claude.
