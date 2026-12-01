## Summary

<!-- A concise description of what this PR does and why. -->

## Type of Change

- [ ] Bug fix (non-breaking change that fixes an issue)
- [ ] New feature (non-breaking change that adds functionality)
- [ ] Performance improvement
- [ ] Refactor / code cleanup
- [ ] Documentation update
- [ ] Breaking change

## Related Issue(s)

Closes #

## Changes Made

<!-- List the files/areas changed and what was done. -->

## Testing Done

- [ ] Builds successfully (`dotnet build SmartMoneyConcepts\SmartMoneyConcepts.csproj --configuration Release` with 0 errors)
- [ ] Tested in Quantower on a live/historical symbol with Volume Analysis enabled
- [ ] Verified Market Structure (BOS / CHoCH / Liquidity Sweeps) and PSAR ZigZag pivots
- [ ] Verified Order Blocks, Value Area / POC / LVN, and mitigation behavior
- [ ] Verified Fair Value Gaps (creation, mitigation, overlap hiding)
- [ ] Tested multi-tick real-time bar updates (Commit / Rollback state integrity)

## Screenshots / Recordings

<!-- Add screenshots of the indicator on a live chart if applicable. -->

## Checklist

- [ ] Code follows the existing style and partial-class structure (`SMC/*.cs`)
- [ ] No new unnecessary heap allocations introduced inside `OnPaintChart`
- [ ] `CommitCollections()` / `RollbackCollections()` updated if new state fields or collections were added
- [ ] `CHANGELOG.md` updated
- [ ] XML doc comments added/updated for changed public/internal members
