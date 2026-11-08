# tests/scripts

Test scripts per work package. Name them `wp<N>-<what>.txt` or `wp<N>-<what>.sh`.

- `*.txt`: `dev.sh run-script X <file>` harness scripts (one harness command per line, `!sub args` runs
  `dev.sh sub X args`, a leading `-` marks a soft step; see the headless harness's own README).
- `*.sh`: shell checks that need no game, or that drive `dev.sh` themselves. They take the instance letter as `$1`.

WP8:
- `wp8-fixture-routes.sh X`: the fixture server (`dev.sh fixture X ...`) and every failure route, checked with curl
  (about 15 s). The instance does not have to be leased; nothing is started.
- `wp8-deploy-checks.sh X`: `dev.sh deploy` with and without Mod Manager v2, `--fresh`, and `lbr_check` on staged
  LeaderboardRedirector files. X must be leased and stopped. The script leaves X with TestHarness only.

Fixture server for the game tests (WP5/WP6):
```
tools/dev.sh fixture $X start basic        # prints the base URL, e.g. http://127.0.0.1:18705
# set Updates.Sources in BepInEx/config/aoq.modManager.cfg to  <base>/registry.json  (or <base>/flaky/registry.json, ...)
tools/dev.sh fixture $X log 20             # request log: method, path, status, bytes, inm=/ims= (conditional request)
tools/dev.sh fixture $X stop               # also done by stop/release
```

Integration (2026-11-08):
- `integ-r1..r5.txt` (registry UI, Browse install with a dependency, manager self-update, popup hotkey gating). They need
  a fixture scenario with an `aoq.modManager` 2.0.1 entry (built from a re-versioned copy of the manager). A
  "Restart now" Yes quits the game, so send that click with `dev.sh cmd`, not inside a script.

Chrome pass (`tests/CHROME-TESTS.md`): `chrome-a.txt` (game-menu button, Close Menu / Game Menu, Close Game confirm,
Mods sort, mod page with the Enabled switch, Settings without "Open Mod Manager").

The shell scripts find the harness through `AOQ_DEV_SH` (path to its `dev.sh`).
