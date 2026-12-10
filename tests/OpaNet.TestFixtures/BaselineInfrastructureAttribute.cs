// -----------------------------------------------------------------------
// <copyright file="BaselineInfrastructureAttribute.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

/// <summary>
/// Marks a test class that belongs to the preservation-baseline machinery (<c>HarnessBaselineCapture</c>,
/// <c>HarnessBaselineTests</c>; architecture 9.5). <see cref="TestInventory"/> leaves the methods of a marked class out
/// of the moved-test inventory, so adding the machinery never changes the inventory of the original tests. The marker
/// is not inherited: a class derived from a marked class is inventoried unless it carries the marker itself.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class BaselineInfrastructureAttribute : Attribute
{
}
