# mm-telemetry: download counter, usage stats, registry Worker + D1, update channels (2026-11-08)

Scripts: `tests/scripts/tel-1.txt` (boot 1, fresh), `tel-2.txt` + `tel-3.txt` (boot 2, stats off in the cfg).
Instance C, fixture scenario `stats` (`registry.json` with services + A 1.2.0 on the beta channel; `registry2.json`
the same with services on 404 routes = a static host). Public 0.5.0, Mod Manager test build + TestHarness (+ UnRevive).

| test | result |
|---|---|
| server `npm test` (43 tests): /dl count + 302 to the listed URL, HEAD not counted, unknown/non-https/malformed = 404 (no open redirect), works without DB; POST /telemetry stored, unlisted mod ids and IP/XFF/UA headers never stored, bad JSON/schema/installId/content-type/size refused, flood cap, no-DB 204; /stats token (header + query, wrong = 401), aggregates only, no install ids in the output; /stats/view CSP + textContent only; cron prune; validator `services` + prerelease-on-stable warning | PASS |
| real `wrangler dev --local` (workerd + local D1, migrations applied, scratch copy, nothing deployed): /health, /dl 302 + counted, POST /telemetry 204 (unlisted mod dropped), /stats 401 without token, JSON with token, /stats/view HTML, `__scheduled` cron | PASS |
| unit (MMUnit 64/64): services parsed, same host only (mirror on another host, other port, http, `//host`, bad/unknown placeholders all ignored with a warning), template filling + escaping, artifact index | PASS |
| boot 1: before the notice nothing is sent (check done, `sent=0`, fixture log has only `GET /registry.json`) | PASS |
| boot 1: first panel open shows the one-time notice (screenshot `testenv/shots/C-tel-notice.png`: text + OK / Turn off) | PASS |
| boot 1: OK -> one `POST /telemetry` 204; body = schema, installId, manager 2.0.0, channel, bepinex, game build + hash, headset null, runtime none, os Proton, mods [] (no paths, names, ids) | PASS |
| boot 1: install B (+ dependency A 1.1.0): `GET /dl/aoq.mmfixture.a/1.1.0/pcvr/0?r=dependency` 302 and `/dl/aoq.mmfixture.b/1.0.0/pcvr/0?r=install` 302, artifacts fetched from the list URLs `/a/...`, staged OK | PASS |
| boot 1: channel Beta -> detail "latest 1.2.0 (beta)", Browse A gets `[BETA]`; Stable -> 1.1.0 | PASS |
| boot 1: static source (`registry2.json`): POST /404/telemetry 404 ignored (`failed=1`, no error), /404/dl pings 404 ignored, install still OK | PASS |
| boot 2: (B + A applied) cfg `ShareAnonymousUsageStats = false`: check + panel open -> no notice, no POST | PASS |
| boot 2: share off + a source URL not reported yet (`registry.json?v=2`): fixture log after it = `GET registry`, `GET /dl/aoq.mmfixture.a/1.2.0/pcvr/0?r=update` 302, `GET /a/MMFixtureA-1.2.0.dll`; no POST | PASS |
| boot 2: Beta channel -> Updates "MM Fixture A 1.1.0 -> 1.2.0" with a BETA badge (screenshot `C-tel-beta-updates.png`), Update staged OK | PASS |
| boot 2: Reset install ID -> new UUID (persisted id from boot 1 was reused until then); share back on -> next check sends once with the new id, channel beta, mods A 1.1.0 + B 1.0.0 (only ids the source lists) | PASS |
| Settings page: `Update channel` (Choice), section `Privacy`: `Share anonymous usage stats` (Toggle), `Reset install ID` (button) | PASS |
| `!errors` after each script; no exceptions | PASS |

Not verified headless: the real `headset` / `runtime` values (no XR in the harness: `headset=null runtime=none`;
OpenComposite detection reads `Plugins/x86_64/openvr_api.dll` for the string "OpenComposite"), `os=Windows` on real
Windows (Proton detected here), real Cloudflare (deploy, custom domain, D1 remote, cron trigger), the GitHub Action.
