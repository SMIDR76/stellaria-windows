# QA checklist for X.Y.Z

Copy this file to `docs/qa/vX.Y.Z.md` when the version starts, add a line for every new feature and fix, and tick
each line with the release build (`artifacts\StellariaSetup-X.Y.Z.exe`). No tag is pushed while a line is unticked;
a line that cannot be tested says why.

## Gate

- [ ] CI is green on the pull request: helper tests, `npm run lint`, `npm test`, launcher build and tests, CodeQL.
- [ ] `scripts\build-release.ps1 -Version X.Y.Z` produces the setup, the portable archive and `SHA256SUMS.txt`; the
      Stellaria icon is on the setup, the helper, the app and the Alt+Tab switcher.
- [ ] `scripts\sandbox-test.ps1` passes in both runs, from a normal terminal:
      - **fresh**: the setup on a clean Windows;
      - **upgrade**: over the latest public release.
      Look at `screen-fresh.png` and `screen-upgrade.png` in `artifacts\sandbox`: one Stellaria bar, no Windows
      taskbar, nothing left over.
- [ ] A beta (`vX.Y.Z-beta.N`) was published as a pre-release and tried by at least one tester for a few days, with
      no open bug from it. Skip only for a fix-only release, and say so here.

## Real setups

- [ ] Update through the app on the maintainer's PC: the update is offered on the Installation page, downloads,
      installs, the app restarts and **favourites, hidden apps, colours and every theme setting are kept**.
- [ ] Two screens or more: one bar and one frame per screen, panels open on the right screen, the Windows taskbar
      is hidden on every screen.
- [ ] With a taskbar tool running (ExplorerPatcher, StartAllBack or Windhawk), or a note saying none was available:
      no second bar, and the taskbar comes back after Stellaria stops.
- [ ] Explorer restarted (`taskkill /F /IM explorer.exe` then `explorer.exe`): the Windows taskbar is hidden again.
- [ ] The launcher opened and closed with the Windows key, Escape and a click outside, and several presses in a row:
      one window, never left on screen.
- [ ] An administrator prompt that Windows opens minimised (a background program asking for rights): a toast, a
      pulsing shield on every bar, and one click opens the prompt. A minimised administrator app comes back from the bar.
- [ ] "Unblock the display" from the app and from the tray menu: the bar comes back and every setting is kept.
- [ ] A laptop on battery, or a note saying none was available.
- [ ] The app's language and the theme's language match after the update, in French and in English.

## New in this version

- [ ] …

## Uninstall

- [ ] Uninstall: the taskbar, its auto-hide, the accent colour and the mode are as before; no Stellaria task or
      folder is left.

Tested by: ________ on ________ with build ________
