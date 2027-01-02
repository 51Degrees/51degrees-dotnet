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
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests;

/// <summary>
/// The middleware reads the form, where an element might accept its fields.
/// </summary>
[TestClass]
public class FormReadingTests
{
    /// <summary>
    /// A request body for these tests.
    /// </summary>
    private sealed class Body : MemoryStream
    {
        private readonly byte[] _text;
        private readonly Task _ready;
        private int _read;

        public Body(string text, Task ready)
        {
            _text = Encoding.UTF8.GetBytes(text);
            _ready = ready;
        }

        public bool Asked { get; private set; }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException("Not supported.");

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Asked = true;
            await _ready.ConfigureAwait(false);
            var read = _text.AsMemory(_read,
                Math.Min(buffer.Length, _text.Length - _read));
            read.CopyTo(buffer);
            _read += read.Length;
            return read.Length;
        }
    }

    private sealed class Accepting
        : FlowElementBase<IElementData, IElementPropertyMetaData>
    {
        public Accepting(string key)
            : base(NullLogger<Accepting>.Instance)
        {
            EvidenceKeyFilter = new EvidenceKeyFilterWhitelist(
                new List<string> { key });
        }

        public object Mark { get; private set; }

        public bool Ran { get; private set; }

        public override string ElementDataKey => "accepting";

        public override IEvidenceKeyFilter EvidenceKeyFilter { get; }

        public override IList<IElementPropertyMetaData> Properties { get; } =
            new List<IElementPropertyMetaData>();

        protected override void ProcessInternal(IFlowData data)
        {
            Ran = true;
            data.TryGetEvidence("query.mark", out object mark);
            Mark = mark;
        }

        protected override void ManagedResourcesCleanup()
        {
        }

        protected override void UnmanagedResourcesCleanup()
        {
        }
    }

    private sealed class Accepted : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    private static Task Send(
        Accepting element,
        Stream body,
        string contentType = "application/x-www-form-urlencoded",
        IFlowElement second = null)
    {
        var builder = new PipelineBuilder(NullLoggerFactory.Instance)
            .AddFlowElement(element);
        if (second != null)
        {
            builder.AddFlowElement(second);
        }
        var pipeline = builder.Build();
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.ContentType = contentType;
        context.Request.Body = body;
        return new FiftyOneMiddleware(
            c => Task.CompletedTask,
            new PipelineResultService(
                new WebRequestEvidenceService(
                    NullLogger<WebRequestEvidenceService>.Instance),
                pipeline),
            new Mock<IFiftyOneJSService>().Object,
            new Mock<IFlowDataProvider>().Object,
            new Mock<ISetHeadersService>().Object).Invoke(context);
    }

    /// <summary>
    /// The field is evidence once the form has been read.
    /// </summary>
    [TestMethod]
    [Timeout(60000)]
    public async Task AcceptedField_IsEvidence()
    {
        var ready = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var element = new Accepting("query.mark");
        // The field is there when the element runs.
        var request = Send(element, new Body("mark=kept", ready.Task));
        Assert.IsFalse(request.IsCompleted);
        ready.SetResult(true);
        await request;

        Assert.AreEqual("kept", element.Mark);
    }

    /// <summary>
    /// The body is not read where no element accepts a field.
    /// </summary>
    [TestMethod]
    public async Task NoFieldAccepted_BodyIsNotRead()
    {
        var body = new Body("mark=kept", Task.CompletedTask);

        await Send(new Accepting("header.user-agent"), body);

        Assert.IsFalse(body.Asked);
    }

    /// <summary>
    /// A form that cannot be read adds no evidence, and the request goes on.
    /// </summary>
    [TestMethod]
    public async Task FormReadFails_RequestGoesOn()
    {
        var element = new Accepting("query.mark");

        await Send(element, new Body("mark=kept",
            Task.FromException(new IOException("Failed."))));

        Assert.IsTrue(element.Ran);
        Assert.IsNull(element.Mark);
    }

    /// <summary>
    /// The request goes on for each form content type.
    /// </summary>
    [TestMethod]
    [DataRow("application/x-www-form-urlencoded")]
    [DataRow("application/x-www-form-urlencoded; a b")]
    [DataRow("multipart/form-data; boundary=x")]
    public async Task UnreadableForm_RequestGoesOn(string contentType)
    {
        var element = new Accepting("query.mark");

        await Send(element, new Body("mark=kept",
            Task.FromException(new InvalidOperationException("Unreadable."))),
            contentType);

        Assert.IsTrue(element.Ran);
        Assert.IsNull(element.Mark);
    }

    /// <summary>
    /// The body is not read where no element accepts a field.
    /// </summary>
    [TestMethod]
    public async Task NoFieldAccepted_BodyIsLeft()
    {
        using var http = new HttpClient(new Accepted());
        using var usage = new ShareUsageBuilder(
                NullLoggerFactory.Instance, http)
            .SetSharePercentage(0)
            .Build();
        var element = new Accepting("header.user-agent");
        var body = new Body("mark=kept", Task.CompletedTask);

        await Send(element, body, second: usage);

        Assert.IsTrue(element.Ran);
        Assert.IsFalse(body.Asked);
    }
}
