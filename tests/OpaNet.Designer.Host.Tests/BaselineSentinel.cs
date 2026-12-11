// -----------------------------------------------------------------------
// <copyright file="BaselineSentinel.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

/// <summary>
/// The service <see cref="DesignerHostBehaviorProbe"/> registers through the factory's <c>configureTestServices</c>
/// and resolves again, to prove the registration reached the host's container unchanged.
/// </summary>
public sealed class BaselineSentinel
{
}
