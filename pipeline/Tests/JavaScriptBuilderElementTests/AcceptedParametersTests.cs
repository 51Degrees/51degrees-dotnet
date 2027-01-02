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

using FiftyOne.Common.TestHelpers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.TypedMap;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.JavaScriptBuilder.Data;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.Data;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FiftyOne.Pipeline.JavaScript.Tests
{
    /// <summary>
    /// The parameters written into the script are the query Evidence whose
    /// keys a Flow Element in the Pipeline accepts, and no others. Most rules
    /// are checked with a mocked Pipeline and with a built one.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/javascript-builder.md#process">Specification</see>
    /// </summary>
    [TestClass]
    public class AcceptedParametersTests
    {
        private readonly TestLoggerFactory _loggerFactory =
            new TestLoggerFactory();

        private delegate bool TryGetDelegate(string key, out object value);

        /// <summary>
        /// The same element with a type that is not public, as an
        /// application's own elements can be.
        /// </summary>
        private sealed class InternalElement : AcceptingElement
        {
            public InternalElement(
                ILoggerFactory loggerFactory,
                Func<IEvidenceKeyFilter> filter,
                string key)
                : base(loggerFactory, filter, key)
            {
            }
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void NotAccepted_IsLeftOut(bool built)
        {
            var script = Render(built, Accepts("query.other"),
                ("query.mark", "markValue42"));

            Assert.IsEmpty(Parameters(script));
            Assert.DoesNotContain("markValue42", script);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void AcceptedByAnotherElement_IsWritten(bool built)
        {
            var script = Render(built, Accepts("query.mark"),
                ("query.mark", "a b&c"),
                ("query.stray", "strayValue42"));

            var parameters = Parameters(script);
            Assert.HasCount(1, parameters);
            Assert.AreEqual("a+b%26c", parameters["mark"]);
            Assert.DoesNotContain("strayValue42", script);
        }

        /// <summary>
        /// The keys the builder itself accepts count, as it is a Flow
        /// Element in the Pipeline too.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void AcceptedByTheBuilder_IsWritten(bool built)
        {
            var script = Render(built, Accepts(),
                (JavaScriptBuilder.Constants.EVIDENCE_OBJECT_NAME, "myObject"));

            var parameters = Parameters(script);
            Assert.HasCount(1, parameters);
            Assert.AreEqual("myObject", parameters[
                JavaScriptBuilder.Constants.EVIDENCE_OBJECT_NAME_SUFFIX]);
        }

        /// <summary>
        /// The filter decides whether letter case matters, and by default
        /// it does not. The parameter keeps the case of the Evidence.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void KeyCase_IsIgnoredAsTheFilterDoes(bool built)
        {
            var evidence = ("QUERY.mARK", (object)"markValue42");

            var ignoring = Parameters(
                Render(built, Accepts("query.Mark"), evidence));
            var minding = Parameters(Render(
                built,
                () => new EvidenceKeyFilterWhitelist(
                    new List<string> { "query.Mark" },
                    StringComparer.Ordinal),
                evidence));

            Assert.HasCount(1, ignoring);
            Assert.AreEqual("markValue42", ignoring["mARK"]);
            Assert.IsEmpty(minding);
        }

        [TestMethod]
        [DataRow(false, "query.session-id")]
        [DataRow(true, "query.session-id")]
        [DataRow(false, "query.sequence")]
        [DataRow(true, "query.sequence")]
        [DataRow(false, "query.humanconfidence")]
        [DataRow(true, "query.humanconfidence")]
        [DataRow(false, "query.humanconfidencepage")]
        [DataRow(true, "query.humanconfidencepage")]
        [DataRow(false, "query.Session-Id")]
        [DataRow(true, "query.Session-Id")]
        public void Excluded_IsLeftOutEvenWhenAccepted(bool built, string key)
        {
            var script = Render(built, Accepts(key, "query.mark"),
                (key, "7"),
                ("query.mark", "markValue42"));

            var parameters = Parameters(script);
            Assert.HasCount(1, parameters);
            Assert.AreEqual("markValue42", parameters["mark"]);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void AcceptedButNotQuery_IsLeftOut(bool built)
        {
            var script = Render(built, Accepts("header.mark", "cookie.mark"),
                ("header.mark", "headerValue42"),
                ("cookie.mark", "cookieValue42"));

            Assert.IsEmpty(Parameters(script));
        }

        /// <summary>
        /// The builder accepts the four keys the specification lists, in any
        /// letter case, and no other query key.
        /// </summary>
        [TestMethod]
        [DataRow("header.host", true)]
        [DataRow("header.protocol", true)]
        [DataRow("query.fod-js-object-name", true)]
        [DataRow("query.fod-js-enable-cookies", true)]
        [DataRow("HEADER.HOST", true)]
        [DataRow("HEADER.PROTOCOL", true)]
        [DataRow("QUERY.FOD-JS-OBJECT-NAME", true)]
        [DataRow("QUERY.FOD-JS-ENABLE-COOKIES", true)]
        [DataRow("query.field", false)]
        [DataRow("query.51D_field", false)]
        [DataRow("query.session-id", false)]
        [DataRow("query.sequence", false)]
        [DataRow("query.anything", false)]
        [DataRow("query.user-agent", false)]
        [DataRow("query.fod-js", false)]
        [DataRow("header.user-agent", false)]
        [DataRow("header.x-query", false)]
        [DataRow("header.cookie", false)]
        [DataRow("cookie.query", false)]
        [DataRow("cookie.51D_field", false)]
        public void BuilderFilter_AcceptsFourKeys(string key, bool accepted)
        {
            Assert.AreEqual(
                accepted, BuildElement().EvidenceKeyFilter.Include(key));
        }

        /// <summary>
        /// Accepted Evidence and Evidence nothing accepts, together.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void MixedEvidence_OnlyTheAcceptedIsWritten(bool built)
        {
            var script = Render(
                built,
                Accepts("query.accepted", "header.x-field",
                    "query.session-id", "query.sequence"),
                ("header.host", "example.com"),
                ("header.x-field", "a-header"),
                ("Query.Accepted", "kept"),
                ("query.field", "left-out"),
                ("query.51D_field", "left-out"),
                ("query.fod-js-object-name", "named"),
                ("query.session-id", "abc-123"),
                ("query.sequence", "1"));

            AssertParameters(script,
                "{'Accepted':'kept','fod-js-object-name':'named'}");
            Assert.DoesNotContain("left-out", script);
        }

        /// <summary>
        /// Evidence as name and value pairs of the query prefix, and the
        /// parameters expected where another element accepts every key, so
        /// a key left out is left out because it is excluded.
        /// </summary>
        [TestMethod]
        [DataRow("session-id=abc|sequence=1|mark=kept", "{'mark':'kept'}")]
        [DataRow(
            "session-id=abc|sequence=3|user-agent=test agent|" +
                "fod-js-object-name=myObj",
            "{'user-agent':'test+agent','fod-js-object-name':'myObj'}")]
        [DataRow(
            "HumanConfidence=sealedValue42|humanconfidencepage=pageId42|" +
                "myparam=myvalue",
            "{'myparam':'myvalue'}")]
        [DataRow(
            "humanconfidence=sealedValue42|HumanConfidencePage=pageId42|" +
                "mark=kept",
            "{'mark':'kept'}")]
        [DataRow("mark=a b&c=d~e|x y=1",
            "{'mark':'a+b%26c%3Dd%7Ee','x+y':'1'}")]
        [DataRow("a b=c d", "{'a+b':'c+d'}")]
        [DataRow(
            "session-id=abc|fod-js-object-name=myFod|" +
                "fod-js-enable-cookies=false",
            "{'fod-js-enable-cookies':'false','fod-js-object-name':'myFod'}")]
        [DataRow("a=1|b=2", "{'a':'1','b':'2'}")]
        [DataRow("a.b=1", "{'a.b':'1'}")]
        [DataRow("Zebra=1|session-id=abc|apple=2|Mango Tree=3",
            "{'Zebra':'1','apple':'2','Mango+Tree':'3'}")]
        public void EveryKeyAccepted_ParametersAreTheQueryEvidence(
            string query, string expected)
        {
            foreach (var built in new[] { false, true })
            {
                var script = Render(
                    built, () => new EveryKeyFilter(), Query(query));

                AssertParameters(script, expected);
                Assert.DoesNotContain("sealedValue42", script);
                Assert.DoesNotContain("pageId42", script);
            }
        }

        /// <summary>
        /// The prefix is found in any letter case.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void PrefixInAnotherCase_IsWritten(bool built)
        {
            AssertParameters(
                Render(built, () => new EveryKeyFilter(),
                    ("Query.Example", "a value")),
                "{'Example':'a+value'}");
        }

        /// <summary>
        /// The builder's own two query keys need no other element.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void BuildersOwnKeys_AreWritten(bool built)
        {
            AssertParameters(
                Render(built, Accepts(), Query(
                    "fod-js-object-name=2 3|fod-js-enable-cookies=1|" +
                    "sequence=3")),
                "{'fod-js-object-name':'2+3','fod-js-enable-cookies':'1'}");
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void OneKeyAndTheSequenceKeysAccepted_OnlyTheOneIsWritten(
            bool built)
        {
            AssertParameters(
                Render(
                    built,
                    Accepts("query.x", "query.session-id", "query.sequence"),
                    Query("x=1|session-id=abc|sequence=3")),
                "{'x':'1'}");
        }

        /// <summary>
        /// With no Pipeline there is no Flow Element to accept a key.
        /// </summary>
        [TestMethod]
        public void NoPipeline_NothingIsWritten()
        {
            var element = BuildElement();

            var script = RenderMocked(element, null,
                ("query.mark", "markValue42"),
                (JavaScriptBuilder.Constants.EVIDENCE_OBJECT_NAME, "myObject"));

            Assert.IsEmpty(Parameters(script));
        }

        /// <summary>
        /// An element that cannot say what it accepts, such as a Cloud
        /// Request Engine that has not reached the cloud, does not stop the
        /// script. It accepts nothing for now, so a key no other element
        /// accepts is not written.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void FilterThrows_ScriptIsRenderedWithNoParameters(bool built)
        {
            var script = Render(built, Throws, ("query.mark", "markValue42"));

            Assert.IsEmpty(Parameters(script));
            AssertOneWarning();
        }

        /// <summary>
        /// The other elements still accept what they accept, wherever the
        /// element that cannot say is in the Pipeline.
        /// </summary>
        [TestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public void FilterThrows_OthersAcceptedIsWritten(
            bool built, bool throwsFirst)
        {
            var accepts = Accepts("query.mark");

            var script = Render(
                built,
                throwsFirst ?
                    new[] { Throws, accepts } :
                    new[] { accepts, Throws },
                ("query.mark", "markValue42"),
                ("query.stray", "strayValue42"));

            AssertParameters(script, "{'mark':'markValue42'}");
            AssertOneWarning();
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void FilterThrows_BuildersOwnKeyIsWritten(bool built)
        {
            var script = Render(built, Throws,
                (JavaScriptBuilder.Constants.EVIDENCE_OBJECT_NAME, "myObject"));

            AssertParameters(script, "{'fod-js-object-name':'myObject'}");
            AssertOneWarning();
        }

        /// <summary>
        /// One warning for the script, however many elements cannot say and
        /// however many keys there are, and whether an element's filter
        /// cannot be read or cannot be asked.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void SeveralFiltersThrow_OneWarning(bool built)
        {
            var script = Render(
                built,
                new[]
                {
                    Throws,
                    () => new ThrowingFilter(),
                    Accepts("query.a", "query.b"),
                },
                Query("a=1|b=2|c=3"));

            AssertParameters(script, "{'a':'1','b':'2'}");
            AssertOneWarning();
        }

        /// <summary>
        /// An element in a parallel group accepts what it accepts, although
        /// another in the group cannot say. That holds where a group is in a
        /// group, and where the element's type is not public.
        /// </summary>
        [TestMethod]
        [DataRow(false, false, false)]
        [DataRow(false, false, true)]
        [DataRow(false, true, false)]
        [DataRow(false, true, true)]
        [DataRow(true, false, false)]
        [DataRow(true, false, true)]
        [DataRow(true, true, false)]
        [DataRow(true, true, true)]
        public void FilterThrowsInAGroup_OthersAcceptedIsWritten(
            bool nested, bool throwsFirst, bool publicType)
        {
            var accepts = Accepts("query.mark");
            IFlowElement accepting = publicType ?
                new AcceptingElement(_loggerFactory, accepts, "accepting") :
                new InternalElement(_loggerFactory, accepts, "accepting");
            var throwing =
                new AcceptingElement(_loggerFactory, Throws, "throwing");
            var group = throwsFirst ?
                new IFlowElement[] { throwing, accepting } :
                new IFlowElement[] { accepting, throwing };
            if (nested)
            {
                group = new[]
                {
                    Group(group),
                    new AcceptingElement(
                        _loggerFactory, Accepts("query.beside"), "beside"),
                };
            }
            using var pipeline = AddBuilderElements(
                new PipelineBuilder(_loggerFactory)
                    .AddFlowElementsParallel(group),
                BuildElement()).Build();
            using var data = pipeline.CreateFlowData();
            foreach (var (key, value) in Query("mark=1|beside=2|stray=3"))
            {
                data.AddEvidence(key, value);
            }
            data.AddEvidence(
                JavaScriptBuilder.Constants.EVIDENCE_OBJECT_NAME, "myObject");

            data.Process();

            AssertParameters(
                data.Get<IJavaScriptBuilderElementData>().JavaScript,
                nested ?
                    "{'mark':'1','beside':'2'," +
                        "'fod-js-object-name':'myObject'}" :
                    "{'mark':'1','fod-js-object-name':'myObject'}");
            AssertOneWarning();
        }

        /// <summary>
        /// An element that cannot say is asked once for a script, as it can
        /// make a request each time. The script's data says that it can lack
        /// a parameter, and doesn't where every element answers.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void Script_AsksEachElementOnce(bool throws)
        {
            var asked = 0;
            using var pipeline = BuildPipeline(BuildElement(), () =>
            {
                asked++;
                return throws ? Throws() : Accepts("query.other")();
            });
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.mark", "markValue42");
            asked = 0;

            data.Process();

            Assert.AreEqual(1, asked);
            var script = (JavaScriptBuilderElementData)
                data.Get<IJavaScriptBuilderElementData>();
            Assert.AreEqual(throws, script.ParametersIncomplete);
        }

        /// <summary>
        /// A parallel group on its own, to put in another. The builder makes
        /// groups of elements only, and the type is internal.
        /// </summary>
        private static IFlowElement Group(IFlowElement[] elements) =>
            (IFlowElement)Activator.CreateInstance(
                typeof(IPipeline).Assembly.GetType(
                    "FiftyOne.Pipeline.Core.FlowElements.ParallelElements",
                    true),
                new object[] { null, elements });

        /// <summary>
        /// The script served when processing failed follows the same rule.
        /// </summary>
        [TestMethod]
        public void FallbackResponse_FollowsTheSameRule()
        {
            var element = BuildElement();
            using var pipeline = BuildPipeline(element, Accepts("query.mark"));
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.mark", "markValue42");
            data.AddEvidence("query.stray", "strayValue42");
            data.Process();
            var json = new Mock<IJsonBuilderElementData>();
            json.Setup(j => j.Json).Returns("{}");

            var script = element.GetFallbackResponse(data, json.Object)
                .JavaScript;

            var parameters = Parameters(script);
            Assert.HasCount(1, parameters);
            Assert.AreEqual("markValue42", parameters["mark"]);
        }

        /// <summary>
        /// A filter that accepts every key.
        /// </summary>
        private sealed class EveryKeyFilter : IEvidenceKeyFilter
        {
            public bool Include(string key) => true;

            public int? Order(string key) => 0;
        }

        /// <summary>
        /// A filter that can be read and then cannot answer.
        /// </summary>
        private sealed class ThrowingFilter : IEvidenceKeyFilter
        {
            public bool Include(string key) =>
                throw new InvalidOperationException("Not ready.");

            public int? Order(string key) =>
                throw new InvalidOperationException("Not ready.");
        }

        /// <summary>
        /// The filter of an element that cannot say what it accepts.
        /// </summary>
        private static IEvidenceKeyFilter Throws() =>
            throw new InvalidOperationException("Not ready.");

        private void AssertOneWarning()
        {
            Assert.AreEqual(1, _loggerFactory.Loggers
                .SelectMany(l => l.ExtendedEntries)
                .Count(e => e.LogLevel == LogLevel.Warning &&
                    e.Exception is InvalidOperationException));
        }

        /// <summary>
        /// Query Evidence from "name=value|name=value".
        /// </summary>
        private static (string, object)[] Query(string pairs) =>
            pairs.Split('|')
                .Select(p => p.Split('=', 2))
                .Select(p => ("query." + p[0], (object)p[1]))
                .ToArray();

        /// <summary>
        /// Checks the parameters in the script against JSON written with
        /// single quotes. The order of the names does not matter.
        /// </summary>
        private static void AssertParameters(string script, string expected)
        {
            CollectionAssert.AreEquivalent(
                JsonSerializer.Deserialize<Dictionary<string, string>>(
                    expected.Replace('\'', '"')),
                Parameters(script));
        }

        private static Func<IEvidenceKeyFilter> Accepts(params string[] keys) =>
            () => new EvidenceKeyFilterWhitelist(keys.ToList());

        /// <summary>
        /// The parameters object in the script, which is not minified.
        /// </summary>
        internal static Dictionary<string, string> Parameters(string script)
        {
            var match = Regex.Match(script,
                @"renderedParameters = function\(\) \{ return (\{.*?\}); \};");
            Assert.IsTrue(match.Success, "The script has no parameters.");
            return JsonSerializer.Deserialize<Dictionary<string, string>>(
                match.Groups[1].Value);
        }

        private JavaScriptBuilderElement BuildElement() =>
            new JavaScriptBuilderElementBuilder(_loggerFactory)
                .SetHost("localhost")
                .SetEndpoint("/json")
                .SetMinify(false)
                .Build();

        private IPipeline BuildPipeline(
            JavaScriptBuilderElement element,
            params Func<IEvidenceKeyFilter>[] filters)
        {
            var builder = new PipelineBuilder(_loggerFactory);
            foreach (var other in AcceptingElements(filters))
            {
                builder.AddFlowElement(other);
            }
            return AddBuilderElements(builder, element).Build();
        }

        private PipelineBuilder AddBuilderElements(
            PipelineBuilder builder,
            JavaScriptBuilderElement element) =>
            builder
                .AddFlowElement(
                    new SequenceElementBuilder(_loggerFactory).Build())
                .AddFlowElement(
                    new JsonBuilderElementBuilder(_loggerFactory).Build())
                .AddFlowElement(element);

        private IEnumerable<IFlowElement> AcceptingElements(
            Func<IEvidenceKeyFilter>[] filters) =>
            filters.Select((f, i) =>
                new AcceptingElement(_loggerFactory, f, "accepting" + i));

        /// <summary>
        /// Renders the script for the Evidence given, in a Pipeline that
        /// holds the builder and other elements, whose filters are given.
        /// </summary>
        /// <param name="built">
        /// True for a Pipeline built with <see cref="PipelineBuilder"/>,
        /// false for a mocked one.
        /// </param>
        /// <param name="filters">
        /// Each gives the filter of one other element.
        /// </param>
        /// <param name="evidence">The Evidence to add.</param>
        private string Render(
            bool built,
            Func<IEvidenceKeyFilter>[] filters,
            params (string Key, object Value)[] evidence)
        {
            var element = BuildElement();
            if (built == false)
            {
                var mock = new Mock<IPipeline>();
                mock.Setup(p => p.EvidenceKeyFilter).Returns(() =>
                {
                    var all = new EvidenceKeyFilterAggregator();
                    foreach (var filter in filters)
                    {
                        all.AddFilter(filter());
                    }
                    all.AddFilter(element.EvidenceKeyFilter);
                    return all;
                });
                mock.Setup(p => p.FlowElements).Returns(
                    AcceptingElements(filters).Append(element).ToList());
                return RenderMocked(element, mock.Object, evidence);
            }

            using var pipeline = BuildPipeline(element, filters);
            using var data = pipeline.CreateFlowData();
            foreach (var (key, value) in evidence)
            {
                data.AddEvidence(key, value);
            }
            data.Process();
            return data.Get<IJavaScriptBuilderElementData>().JavaScript;
        }

        private string Render(
            bool built,
            Func<IEvidenceKeyFilter> filter,
            params (string Key, object Value)[] evidence) =>
            Render(built, new[] { filter }, evidence);

        private static string RenderMocked(
            JavaScriptBuilderElement element,
            IPipeline pipeline,
            params (string Key, object Value)[] evidence)
        {
            var values = evidence.ToDictionary(e => e.Key, e => e.Value);
            var flowData = new Mock<IFlowData>();
            flowData.Setup(d => d.Pipeline).Returns(pipeline);
            flowData.Setup(d => d.TryGetEvidence(
                    It.IsAny<string>(), out It.Ref<object>.IsAny))
                .Returns(new TryGetDelegate((string key, out object value) =>
                    values.TryGetValue(key, out value)));
            flowData.Setup(d => d.Get<IJsonBuilderElementData>())
                .Returns(() => new JsonBuilderElementData(
                    new Mock<ILogger<JsonBuilderElementData>>().Object,
                    pipeline)
                {
                    Json = "{}"
                });
            flowData.Setup(d => d.GetEvidence().AsDictionary())
                .Returns(values);
            IJavaScriptBuilderElementData data = null;
            flowData.Setup(d => d.GetOrAdd(
                    It.IsAny<ITypedKey<IJavaScriptBuilderElementData>>(),
                    It.IsAny<Func<IPipeline, IJavaScriptBuilderElementData>>()))
                .Returns<ITypedKey<IJavaScriptBuilderElementData>,
                    Func<IPipeline, IJavaScriptBuilderElementData>>((k, f) =>
                    {
                        data = f(pipeline);
                        return data;
                    });

            element.Process(flowData.Object);

            Assert.IsNotNull(data, "No script was rendered.");
            return data.JavaScript;
        }
    }
}
