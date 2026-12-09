// -----------------------------------------------------------------------
// <copyright file="E2eBase.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
//
// Intentionally empty. The generated E2eBase / SetupSkippedException pair
// (docs/forge/e2e.md Stage 7.3) is not used by story 'harness:IMPLEMENT-E2E-USING-':
// no step class derives from it, and its "missing env-var => yellow skip"
// contract contradicts the story's environment contract, where every
// dependency self-provisions in the test process and no scenario skips
// (docs/stories/harness-IMPLEMENT-E2E-USING/e2e-scenarios.md, Phase 1 Setup).
// OPANET_E2E_FS_ROOT and OPANET_ACCEPTANCE_JOURNAL are optional and are read
// by TempDirFixture / AcceptanceRun, never required here.
