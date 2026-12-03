## What and why
<!-- One or two sentences. Link the issue. -->

## Checklist
- [ ] `scripts\build.ps1` passes on Windows (or portable-core tests pass for a Core-only change)
- [ ] New logic is in `LinuXperience.Core` with tests
- [ ] Any new Windows setting change is captured in the backup and restored by "Turn off" (test included)
- [ ] No new polling, resident work, startup entry, service or admin requirement (or explained below)
- [ ] User-supplied files are validated
- [ ] Docs and CHANGELOG updated; no performance/battery numbers without recorded runs attached
- [ ] New assets are original or licensed compatibly and listed in THIRD_PARTY_NOTICES.md

## Notes for the reviewer
