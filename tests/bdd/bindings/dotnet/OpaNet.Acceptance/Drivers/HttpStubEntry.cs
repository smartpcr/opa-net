// -----------------------------------------------------------------------
// <copyright file="HttpStubEntry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Time.Testing;
using OpaNet.TestFixtures;

/// <summary>
/// A running stub of a case, kept in <see cref="Hosting.AcceptanceCase.Items"/> under
/// <c><see cref="HttpStubDriver.ItemPrefix"/>&lt;name&gt;</c> and pushed on the case's resource stack as
/// <c>httpstub &lt;name&gt;</c>. It owns the fixture and the server certificate the driver loaded from <c>tls</c>, so
/// disposing it stops the server (releasing the port) and then releases the certificate.
/// </summary>
public sealed class HttpStubEntry : IAsyncDisposable
{
    private int disposed;

    /// <summary>Initializes a new instance of the <see cref="HttpStubEntry"/> class.</summary>
    /// <param name="name">The stub name.</param>
    /// <param name="fixture">The started fixture; the entry disposes it.</param>
    /// <param name="time">The clock the stub's response delays wait on.</param>
    /// <param name="certificate">The server certificate the driver loaded, or <see langword="null"/>; the entry disposes it.</param>
    public HttpStubEntry(string name, LoopbackHttpFixture fixture, FakeTimeProvider time, X509Certificate2? certificate)
    {
        this.Name = name;
        this.Fixture = fixture;
        this.Time = time;
        this.Certificate = certificate;
    }

    /// <summary>Gets the stub name.</summary>
    public string Name { get; }

    /// <summary>Gets the fixture serving the stub.</summary>
    public LoopbackHttpFixture Fixture { get; }

    /// <summary>Gets the clock the stub's response delays wait on.</summary>
    public FakeTimeProvider Time { get; }

    /// <summary>Gets the server certificate the entry owns, or <see langword="null"/> for plain HTTP.</summary>
    public X509Certificate2? Certificate { get; }

    /// <summary>Gets a value indicating whether the entry has been disposed.</summary>
    public bool IsDisposed => Volatile.Read(ref this.disposed) != 0;

    /// <summary>Gets a value indicating whether a request is still being handled.</summary>
    public bool StillRunning => this.Fixture.ActiveRequests > 0;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await this.Fixture.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            this.Certificate?.Dispose();
        }
    }
}
