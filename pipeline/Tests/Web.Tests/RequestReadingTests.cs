/* *********************************************************************
 * This Original Work is copyright of 51 Degrees Mobile Experts Limited.
 * Copyright 2027 51 Degrees Mobile Experts Limited, Davidson House,
 * Forbury Square, Reading, Berkshire, United Kingdom RG1 3EU.
 *
 * This Original Work is licensed under the European Union Public Licence
 * (EUPL) v.1.2 and is subject to its terms as set out below.
 *
 * If a copy of the EUPL was not distributed with this file, You can obtain
 * one at https://opensource.org/licenses/EUPL-1.2.
 *
 * The 'Compatible Licences' set out in the Appendix to the EUPL (as may be
 * amended by the European Commission) shall be deemed incompatible for
 * the purposes of the Work and the provisions of the compatibility
 * clause in Article 5 of the EUPL shall not apply.
 *
 * If using the Work as, or as part of, a network application, by
 * including the attribution notice(s) required under Article 5 of the EUPL
 * in the end user terms of the application under an appropriate heading,
 * such notice(s) shall fulfill the requirements of that article.
 * ********************************************************************* */

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests;

/// <summary>
/// What the web integration logs, and which Evidence it adds, where a part of
/// a request cannot be read.
/// </summary>
[TestClass]
public class RequestReadingTests
{
    private static readonly LoggerFactory Loggers = new();

    private readonly Mock<ILogger<WebRequestEvidenceService>> _logger = new();

    /// <summary>
    /// A form that is not valid is logged at Information, the rest of the
    /// Evidence is collected, and a site that reads the form gets the error.
    /// </summary>
    [TestMethod]
    public void InvalidForm_IsLoggedAndTheRestIsCollected()
    {
        var context = Post(
            "multipart/form-data; boundary=x",
            new MemoryStream(Encoding.UTF8.GetBytes("--x\r\nbroken")));

        var evidence = Collect(context);

        Assert.AreEqual("1.2.3.4", evidence["server.client-ip"]);
        CollectionAssert.AreEqual(new[] { LogLevel.Information }, Logged());
        Assert.ThrowsExactly<InvalidDataException>(
            () => context.Request.Form);
    }

    /// <summary>
    /// Any other error from the form ends the collection, and is logged as a
    /// warning.
    /// </summary>
    [TestMethod]
    public void FormThatThrows_EndsTheCollection()
    {
        var body = new Mock<Stream>();
        body.SetupGet(s => s.CanRead).Returns(true);
        body.Setup(s => s.ReadAsync(
                It.IsAny<Memory<byte>>(),
                It.IsAny<System.Threading.CancellationToken>()))
            .Throws<InvalidOperationException>();

        var evidence = Collect(
            Post("application/x-www-form-urlencoded", body.Object));

        Assert.AreEqual("header", evidence["header.wanted"]);
        Assert.IsFalse(evidence.ContainsKey("server.client-ip"));
        CollectionAssert.AreEqual(new[] { LogLevel.Warning }, Logged());
    }

    /// <summary>
    /// An error from the session, or from one of its values, ends the
    /// collection, and is logged as a warning.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SessionThatThrows_EndsTheCollection(bool keysThrow)
    {
        var session = new Mock<ISession>();
        if (keysThrow)
        {
            session.SetupGet(s => s.Keys).Throws<InvalidOperationException>();
        }
        else
        {
            byte[] value;
            session.SetupGet(s => s.Keys).Returns(new[] { "key" });
            session.Setup(s => s.TryGetValue("key", out value))
                .Throws<InvalidOperationException>();
        }
        var feature = new Mock<ISessionFeature>();
        feature.SetupGet(f => f.Session).Returns(session.Object);
        var context = Post("text/plain", new MemoryStream());
        context.Features.Set(feature.Object);

        var evidence = Collect(context);

        Assert.AreEqual("header", evidence["header.wanted"]);
        Assert.IsFalse(evidence.ContainsKey("server.client-ip"));
        CollectionAssert.AreEqual(new[] { LogLevel.Warning }, Logged());
    }

    /// <summary>
    /// An element that cannot give its filter is asked for it once in a
    /// request. That ends the collection, and is logged as a warning.
    /// </summary>
    [TestMethod]
    public void FilterThatThrows_IsAskedForOnce()
    {
        var reads = 0;
        var ready = true;
        var element = new Mock<IFlowElement>();
        element.SetupGet(e => e.ElementDataKey).Returns("element");
        element.SetupGet(e => e.Properties)
            .Returns(new List<IElementPropertyMetaData>());
        element.SetupGet(e => e.EvidenceKeyFilter).Returns(() =>
        {
            reads++;
            return ready
                ? new EvidenceKeyFilterWhitelist(new List<string>())
                : throw new InvalidOperationException();
        });
        using var pipeline = new PipelineBuilder(Loggers)
            .AddFlowElement(element.Object)
            .Build();
        using var data = pipeline.CreateFlowData();
        ready = false;
        reads = 0;

        new WebRequestEvidenceService(_logger.Object).AddEvidenceFromRequest(
            data, Post("text/plain", new MemoryStream()).Request);

        Assert.AreEqual(1, reads);
        CollectionAssert.AreEqual(new[] { LogLevel.Warning }, Logged());
    }

    private static HttpContext Post(string type, Stream body)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.ContentType = type;
        context.Request.Body = body;
        context.Request.Headers["wanted"] = "header";
        context.Connection.RemoteIpAddress = IPAddress.Parse("1.2.3.4");
        return context;
    }

    private Dictionary<string, object> Collect(HttpContext context)
    {
        using var pipeline = Build();
        using var data = pipeline.CreateFlowData();
        new WebRequestEvidenceService(_logger.Object)
            .AddEvidenceFromRequest(data, context.Request);
        return data.GetEvidence().AsDictionary()
            .ToDictionary(e => e.Key, e => e.Value);
    }

    private LogLevel[] Logged() => _logger.Invocations
        .Where(i => i.Method.Name == nameof(ILogger.Log))
        .Select(i => (LogLevel)i.Arguments[0]).ToArray();

    /// <summary>
    /// A Pipeline that wants one header, one parameter, and the client's
    /// address.
    /// </summary>
    private static IPipeline Build()
    {
        var element = new Mock<IFlowElement>();
        element.SetupGet(e => e.ElementDataKey).Returns("element");
        element.SetupGet(e => e.Properties)
            .Returns(new List<IElementPropertyMetaData>());
        element.SetupGet(e => e.EvidenceKeyFilter).Returns(
            new EvidenceKeyFilterWhitelist(new List<string>
            {
                "header.wanted", "query.wanted", "server.client-ip",
            }));
        return new PipelineBuilder(Loggers)
            .AddFlowElement(element.Object)
            .Build();
    }
}
