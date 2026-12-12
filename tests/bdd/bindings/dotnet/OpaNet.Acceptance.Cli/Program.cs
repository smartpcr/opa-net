// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

using Bdd.Suite.Run;
using OpaNet.Acceptance;
using OpaNet.Acceptance.Cli.Ledger;
using OpaNet.Acceptance.Ledger;

// The ledger verb (AD-6), invoked as `suiterun ledger ...` (this assembly is `suiterun`), edits and reports the
// case tags and tests/bdd/stages.yaml; it is checked before the runtime so lint, list, run and the other runtime
// verbs behave as before.
if (args.Length > 0 && args[0] == "ledger")
{
    return LedgerCommand.Run(args[1..], Console.Out, Console.Error);
}

// The expected verb (Stage 6.7), `suiterun expected --selection <s> --assembly <dll> --out <file>`, writes the
// acceptance-expected.json of a selection, stamped with the D-12 head commit; run-acceptance-selection.ps1 calls it.
if (args.Length > 0 && args[0] == "expected")
{
    return ExpectedCommand.Run(args[1..], Console.Out, Console.Error);
}

// One command line, one exit code: the runtime does the rest. Lint, list, actions and --dry-run never
// call an OpaNet action, so they work while every handler is still a stub.
return Runner.Run(args, Console.Out, Console.Error, new OpaNetExtension());
