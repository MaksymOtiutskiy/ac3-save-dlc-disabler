# AC3 Save DLC Disabler

[Українська](README.uk.md)

Removes DLC requirements from Assassin's Creed III (2012, PC, Ubisoft Connect) save files.
It helps when the game reports a save as damaged because it was made with DLC that your copy no longer has.

The tool does not unlock DLC, contains no game files and does not bypass ownership checks.

## Usage

Download `Ac3SaveDlcDisabler.exe` from Releases and double-click it. Nothing else has to be installed.
Windows 10 or 11 is required; both already include .NET Framework 4.

The program is not digitally signed, so SmartScreen may show a warning. You can also build it from source.

1. Close the game and turn off cloud saves in Ubisoft Connect.
2. Type the number of a save and press Enter.
3. Type `a` to disable all DLC, or type the numbers you want to disable with commas, for example `2,4,6`.
4. Type `w`, then `y`. The original is first copied to `backups\<date>` in the save folder.
5. Do the same for `2.save` (game options).

Press `l` on the main screen to switch between English and Ukrainian. All folders can be changed in settings (`s`).
Settings are kept in the registry, in `HKEY_CURRENT_USER\Software\ac3-save-dlc-disabler`, and only after you change something.

### Moving DLC files

Press `d` on the main screen to move DLC files out of the game folder or return them, all at once or by number.
The game folder is read from the Ubisoft Connect registry entry and accepted only if it contains `AC3SP.exe`. Otherwise, set it in settings.

By default the files go to `DLC_backup` in the game folder. Nothing is deleted or overwritten.
Move `DLC_backup` elsewhere before uninstalling the game, because the uninstaller may delete the whole folder.
DLC 4 and the `DLC_AI` files come with the game and stay in place. After moving files out, disable the same DLC in your saves.

### Command line

For example, to disable DLC 2, 4 and 6:

```powershell
.\Ac3SaveDlcDisabler.exe disable "C:\path\to\savegames\<account>\54\1.save" 2,4,6
```

Use `all` instead of the numbers to disable everything. `show` prints what a save requires:

```powershell
.\Ac3SaveDlcDisabler.exe show "C:\path\to\savegames\<account>\54\1.save"
```

Move DLC files out of the game folder and back:

```powershell
.\Ac3SaveDlcDisabler.exe move-out all
.\Ac3SaveDlcDisabler.exe move-back 2,6
```

## DLC numbers

| Number | Content |
|---|---|
| 2 | The Benedict Arnold Missions |
| 3 | Most likely The Hidden Secrets Pack (by elimination, not confirmed) |
| 4 | Language data, no story content |
| 6 | The Tyranny of King Washington, episode 1: The Infamy |
| 8 | The Tyranny of King Washington, episode 2: The Betrayal |
| 10 | The Tyranny of King Washington, episode 3: The Redemption |

The numbers match the `*_<number>_dlc.forge` files in the game folder.

Any other number a save contains is shown as `DLC <number>` and can be disabled the same way.
The Battle Hardened Pack is multiplayer only; it was not seen in the saves that were checked, so its number is unknown.

## Good to know

- When the game saves, it writes the DLC it finds in the game folder back into the list. If you remove DLC files after that, the save may stop loading again and has to be fixed again.
- Editing a save never touches game files. DLC files are moved only when you ask for it.
- Tested in game on one Ubisoft Connect copy.

## Build and test

```powershell
.\build.cmd
```

This uses the C# compiler included with Windows. The program is written to `dist`, and the tests run automatically.

The XOR encoding matches the description in the [ACST FAQ](https://github.com/linuslin0/ACST/blob/master/FAQ.md).

## License

[MIT](LICENSE). This is an unofficial project, not affiliated with Ubisoft.
