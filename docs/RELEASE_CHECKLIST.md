# FlowDesk — Release Checklist

- [ ] All items in [ACCEPTANCE_CRITERIA.md](ACCEPTANCE_CRITERIA.md) verified, exceptions listed in [KNOWN_LIMITATIONS.md](KNOWN_LIMITATIONS.md)
- [ ] `dotnet test` (or project equivalent) passes from a clean clone
- [ ] Independent review by Antigravity; no open critical or high finding
- [ ] Real window tested: Turkish and English, light and dark, close and reopen
- [ ] Dependency vulnerability scan clean; [LICENSE_REVIEW.md](LICENSE_REVIEW.md) complete; `THIRD_PARTY_NOTICES.md` shipped
- [ ] Portable win-x64 package built, `SHA256SUMS.txt` verified, started from an empty folder
- [ ] README (EN, TR), user guide, real screenshots, CHANGELOG and release notes written
- [ ] SmartScreen notice for the unsigned executable documented
- [ ] Published to GitHub only after explicit user approval
