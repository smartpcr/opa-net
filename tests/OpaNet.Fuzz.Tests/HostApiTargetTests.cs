// -----------------------------------------------------------------------
// <copyright file="HostApiTargetTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Tests;

using System.Net;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Fuzz.Targets;

/// <summary>
/// FUZ-006: a spec the client cannot send is an expected <c>invalid_request</c> that never reaches the host, while a 5xx
/// or an exception out of the host stays a crash finding.
/// </summary>
[TestClass]
public sealed class HostApiTargetTests
{
    [TestMethod]
    [DataRow("{\"method\":\"POST\",\"path\":\"/api/v1/eval\",\"repeat\":\"bad\"}")]
    [DataRow("{\"method\":\"POST\",\"path\":\"/api/v1/eval\",\"repeat\":1.5}")]
    [DataRow("{\"method\":\"POST\",\"path\":\"/api/v1/eval\",\"repeat\":99999999999}")]
    [DataRow("{\"method\":7,\"path\":\"/healthz\"}")]
    [DataRow("{\"method\":\"GE T\",\"path\":\"/healthz\"}")]
    [DataRow("{\"method\":\"\",\"path\":\"/healthz\"}")]
    [DataRow("{\"method\":\"POST\",\"path\":\"/api/v1/eval\",\"bodyBase64\":\"not base64!\"}")]
    [DataRow("{\"method\":\"POST\",\"path\":\"/api/v1/eval\",\"body\":\"{}\",\"contentType\":\"no slash\"}")]
    [DataRow("{\"method\":\"GET\",\"path\":\"//elsewhere.example/healthz\"}")]
    [DataRow("{\"method\":\"GET\",\"path\":\"http://elsewhere.example/healthz\"}")]
    [DataRow("{\"method\":\"PUT\",\"path\":\"/api/v1/workspaces/w1/files/a%00b.rego\",\"body\":\"package x\\n\"}")]
    public void AMalformedSpecIsAnInvalidRequestThatNeverReachesTheHost(string input)
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        var result = FuzzRunner.ExecuteOne(Target(handler), input);

        result.Should().Be(FuzzResult.Error(HostApiTarget.InvalidRequest));
        handler.Requests.Should().Be(0);
    }

    [TestMethod]
    [DataRow("{\"method\":\"GET\",\"path\":\"/x\\ud800\"}")]
    [DataRow("{\"method\":\"POST\",\"path\":\"/api/v1/eval\",\"body\":\"\\udc00\"}")]
    public void ALoneSurrogateInASpecIsNotACrash(string input)
    {
        var result = FuzzRunner.ExecuteOne(Target(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))), input);

        result.Kind.Should().NotBe(FuzzOutcomeKind.Crash, result.Message);
    }

    [TestMethod]
    public void AWellFormedSpecIsSentWithItsMethodPathBodyAndRepeat()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var result = FuzzRunner.ExecuteOne(Target(handler), "{\"method\":\"PUT\",\"path\":\"/api/v1/workspaces/w1/files/a.rego\",\"body\":\"ab\",\"contentType\":\"text/plain\",\"repeat\":3}");

        result.Should().Be(FuzzResult.Error("404"));
        handler.Last!.Method.Should().Be(HttpMethod.Put);
        handler.Last.RequestUri.Should().Be(new Uri("http://localhost/api/v1/workspaces/w1/files/a.rego"));
        handler.LastBody.Should().Be("ababab");
    }

    [TestMethod]
    public void TextThatIsNotASpecIsPostedToEval()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));

        FuzzRunner.ExecuteOne(Target(handler), "{\"query\": 1").Should().Be(FuzzResult.Error("400"));

        handler.Last!.Method.Should().Be(HttpMethod.Post);
        handler.Last.RequestUri!.AbsolutePath.Should().Be("/api/v1/eval");
        handler.LastBody.Should().Be("{\"query\": 1");

        FuzzRunner.ExecuteOne(Target(handler), "{\"quer\uD800y\": 1").Should().Be(FuzzResult.Error("400"), "a raw lone surrogate is still plain text");
        handler.Requests.Should().Be(2);
    }

    [TestMethod]
    public void A5xxIsACrashFinding()
    {
        var result = FuzzRunner.ExecuteOne(Target(new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))), "{\"path\":\"/healthz\"}");

        result.Kind.Should().Be(FuzzOutcomeKind.Crash);
        result.ExceptionType.Should().Be(typeof(FuzzInvariantException).FullName);
        result.Message.Should().Contain("500");
    }

    [TestMethod]
    public void AnExceptionOutOfTheHostIsACrashFinding()
    {
        var result = FuzzRunner.ExecuteOne(Target(new RecordingHandler(_ => throw new InvalidOperationException("host fault"))), "{\"path\":\"/healthz\"}");

        result.Kind.Should().Be(FuzzOutcomeKind.Crash);
        result.ExceptionType.Should().Be(typeof(InvalidOperationException).FullName);
        result.Message.Should().Be("host fault");
    }

    private static HostApiTarget Target(RecordingHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") });

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        public HttpRequestMessage? Last { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests++;
            this.Last = request;
            this.LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return respond(request);
        }
    }
}
