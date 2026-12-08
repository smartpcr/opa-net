// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

using Bdd.Suite.Run;
using OpaNet.Acceptance;

// One command line, one exit code: the runtime does the rest. Lint, list, actions and --dry-run never
// call an OpaNet action, so they work while every handler is still a stub.
return Runner.Run(args, Console.Out, Console.Error, new OpaNetExtension());
