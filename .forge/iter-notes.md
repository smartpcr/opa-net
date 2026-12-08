# Iteration 2 notes (qa-e2e, Stage 1.5)

- Added the 2 D-12 headSha scenarios required by the revised plan (#89), plus a step on the committed-tree scenario that checks the manifest headSha equals HeadSha.FromProcess(). The step file reaches `suiterun` (OpaNet.Acceptance.Cli.Ledger.HeadSha) through Harness.CallStaticIn.
- My branch: 0/13, because the impl types aren't on it. At impl 34ea0e3, in a temp worktree with my 3 files copied in: 13/13 passed.
- Did not merge origin/main myself (merge only through Forge); #89 only changes implementation-plan.md.
- Iteration 2 diff is about 250 lines (feature file and step file only).
- Remaining: none on the QA side; the overall pass depends on the impl branch landing.
