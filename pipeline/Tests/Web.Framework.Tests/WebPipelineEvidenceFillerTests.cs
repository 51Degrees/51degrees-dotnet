/* *********************************************************************
 * This Original Work is copyright of 51 Degrees Mobile Experts Limited.
 * Copyright 2026 51 Degrees Mobile Experts Limited, Davidson House,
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
using FiftyOne.Pipeline.Core.Exceptions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using NSubstitute.ReceivedExtensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Configuration;

namespace FiftyOne.Pipeline.Web.Framework.Tests
{
    [TestClass]
    public class WebPipelineEvidenceFillerTests
    {
        private class FakeException : Exception
        {
            public FakeException(): base() { }
            public FakeException(string msg) : base(msg) { }
            public FakeException(string msg, Exception ex) : base(msg, ex) { }
        }


        [TestMethod]
        public void TestConstructor_Ok()
        {
            var filter = Substitute.For<IEvidenceKeyFilter>();
            var fakeData = Substitute.For<IFlowData>();
            fakeData.EvidenceKeyFilter.Returns(filter);
            
            var filler = new WebPipeline.EvidenceFiller(fakeData);

            _ = fakeData.Received(1).EvidenceKeyFilter;
            Assert.IsNull(filler.Errors);
        }

        [TestMethod]
        [ExpectedException(typeof(NullReferenceException))] // pass through (not explicitly handled)
        public void TestConstructor_Error_OnNullData()
        {
            var filler = new WebPipeline.EvidenceFiller((IFlowData)null);
        }

        [TestMethod]
        [ExpectedException(typeof(PipelineException))]
        public void TestConstructor_Error_OnNullFilter()
        {
            IEvidenceKeyFilter noFilter = null;
            var fakeData = Substitute.For<IFlowData>();
            fakeData.EvidenceKeyFilter.Returns(noFilter);

            var filler = new WebPipeline.EvidenceFiller(fakeData);
        }

        [TestMethod]
        [ExpectedException(typeof(FakeException))]
        public void TestConstructor_Error_OnGetFilter()
        {
            var fakeData = Substitute.For<IFlowData>();
            fakeData.EvidenceKeyFilter.Returns(x => { throw new FakeException("no filter"); });

            var filler = new WebPipeline.EvidenceFiller(fakeData);
        }

        [TestMethod]
        public void TestCheckToAdd_Ok()
        {
            var fakeData = Substitute.For<IFlowData>();

            var filter = Substitute.For<IEvidenceKeyFilter>();
            filter.Include(Arg.Any<string>()).Returns(x => ((string)x[0]).Contains("s"));
            fakeData.EvidenceKeyFilter.Returns(filter);

            var testData = new Dictionary<string, string>()
            {
                { "crabby", "crabs" },
                { "sleepy", "beetle" },
                { "zummy", "fish" },
                { "gloomy", "day" },
                { "fishy", "cat" },
                { "raw", "beef" },
            };


            var filler = new WebPipeline.EvidenceFiller(fakeData);
            foreach ( var data in testData )
            {
                filler.CheckAndAdd(data.Key, data.Value);
            }

            _ = fakeData.Received(1).EvidenceKeyFilter;
            filter.Received(testData.Count).Include(Arg.Any<string>());
            Assert.IsNull(filler.Errors);
            fakeData.Received(2).AddEvidence(Arg.Any<string>(), Arg.Any<string>());
            fakeData.Received(1).AddEvidence("sleepy", "beetle");
            fakeData.Received(1).AddEvidence("fishy", "cat");
        }

        [TestMethod]
        public void TestCheckToAdd_Error_OnAddEvidence()
        {
            var fakeData = Substitute.For<IFlowData>();

            var filter = Substitute.For<IEvidenceKeyFilter>();
            filter.Include(Arg.Any<string>()).Returns(x => ((string)x[0])?.Contains("s") != false);
            fakeData.EvidenceKeyFilter.Returns(filter);
            fakeData
                .When(x => x.AddEvidence(Arg.Is((string)null), Arg.Any<object>()))
                .Do(x => throw new ArgumentNullException());

            var testData = new string[][]
            {
                new string[2]{ "crabby", "crabs" },
                new string[2]{ null, "void" },
                new string[2]{ "sleepy", "beetle" },
                new string[2]{ "zummy", "fish" },
                new string[2]{ null, "hell" },
                new string[2]{ "gloomy", "day" },
                new string[2]{ "fishy", "cat" },
                new string[2]{ null, "the end" },
                new string[2]{ "raw", "beef" },
            };


            var filler = new WebPipeline.EvidenceFiller(fakeData);
            foreach (var data in testData)
            {
                filler.CheckAndAdd(data[0], data[1]);
            }

            _ = fakeData.Received(1).EvidenceKeyFilter;
            filter.Received(testData.Length).Include(Arg.Any<string>());
            Assert.IsNotNull(filler.Errors);
            Assert.AreEqual(3, filler.Errors.Count);
            foreach (var error in filler.Errors)
            {
                Assert.IsInstanceOfType<ArgumentNullException>(error);
            }
            fakeData.Received(5).AddEvidence(Arg.Any<string>(), Arg.Any<string>());
            fakeData.Received(1).AddEvidence(null, "void");
            fakeData.Received(1).AddEvidence("sleepy", "beetle");
            fakeData.Received(1).AddEvidence(null, "hell");
            fakeData.Received(1).AddEvidence("fishy", "cat");
            fakeData.Received(1).AddEvidence(null, "the end");
        }

        [TestMethod]
        public void TestCheckToAdd_Error_OnInclude()
        {
            var fakeData = Substitute.For<IFlowData>();

            var filter = Substitute.For<IEvidenceKeyFilter>();
            filter.Include(Arg.Any<string>()).Returns(x =>
            {
                if (x[0] is null)
                {
                    throw new ArgumentNullException();  // <--- thrown here
                }
                return ((string)x[0]).Contains("s");
            });
            fakeData.EvidenceKeyFilter.Returns(filter);

            var testData = new string[][]
            {
                new string[2]{ "crabby", "crabs" },
                new string[2]{ null, "void" },
                new string[2]{ "sleepy", "beetle" },
                new string[2]{ "zummy", "fish" },
                new string[2]{ null, "hell" },
                new string[2]{ "gloomy", "day" },
                new string[2]{ "fishy", "cat" },
                new string[2]{ null, "the end" },
                new string[2]{ "raw", "beef" },
            };


            var filler = new WebPipeline.EvidenceFiller(fakeData);
            foreach (var data in testData)
            {
                filler.CheckAndAdd(data[0], data[1]);
            }

            _ = fakeData.Received(1).EvidenceKeyFilter;
            filter.Received(testData.Length).Include(Arg.Any<string>());
            Assert.IsNotNull(filler.Errors);
            Assert.AreEqual(3, filler.Errors.Count);
            foreach (var error in filler.Errors)
            {
                Assert.IsInstanceOfType<ArgumentNullException>(error);
            }
            fakeData.Received(2).AddEvidence(Arg.Any<string>(), Arg.Any<string>());
            fakeData.Received(1).AddEvidence("sleepy", "beetle");
            fakeData.Received(1).AddEvidence("fishy", "cat");
        }

        /// <summary>
        /// The method, the path and the whole query string are added where
        /// an element asks for them, and the path and the query keep their
        /// percent escapes. A 'Uri' would decode them, and these values
        /// rebuild the text an HTTP message signature was made over, where
        /// one changed byte makes a valid signature read as invalid.
        /// </summary>
        [TestMethod]
        public void RequestLine_KeepsEscapes()
        {
            var filter = Substitute.For<IEvidenceKeyFilter>();
            filter.Include(Arg.Any<string>()).Returns(true);
            var fakeData = Substitute.For<IFlowData>();
            fakeData.EvidenceKeyFilter.Returns(filter);
            var request = new System.Web.HttpRequest(
                string.Empty,
                "http://example.com/a%2Fb/c%20d",
                "q=%2Fx%20y&r=1");

            var filler = new WebPipeline.EvidenceFiller(fakeData);
            filler.AddRequestLineToEvidence(request);

            fakeData.Received(1).AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_METHOD_KEY, "GET");
            fakeData.Received(1).AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY, "/a%2Fb/c%20d");
            fakeData.Received(1).AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
                "q=%2Fx%20y&r=1");
        }

        /// <summary>
        /// Session values are named with the 'session' prefix, whether
        /// they are kept for usage sharing or added where an element asks
        /// for them, so the usage sharing rule that shares only the values
        /// starting 51D_ applies to them.
        /// </summary>
        [TestMethod]
        public void SessionForUsageSharing_UsesTheSessionPrefix()
        {
            var session = Substitute.For<System.Web.HttpSessionStateBase>();
            session.Keys.Returns(new System.Collections.Specialized
                .NameValueCollection { { "secret", "x" } }.Keys);
            session["secret"].Returns("value");
            var values = new Dictionary<string, object>();

            var filler = WebPipeline.EvidenceFiller.ForValues(values);
            filler.AddSessionToEvidence(session);

            CollectionAssert.AreEquivalent(
                new[] { "session.secret", "session.session" },
                values.Keys.ToArray());
            Assert.AreEqual("value", values["session.secret"]);
        }

        /// <summary>
        /// Where an element asks for session values, they have the
        /// 'session' prefix too.
        /// </summary>
        [TestMethod]
        public void SessionForEvidence_UsesTheSessionPrefix()
        {
            var filter = Substitute.For<IEvidenceKeyFilter>();
            filter.Include(Arg.Any<string>()).Returns(true);
            var fakeData = Substitute.For<IFlowData>();
            fakeData.EvidenceKeyFilter.Returns(filter);
            var session = Substitute.For<System.Web.HttpSessionStateBase>();
            session.Keys.Returns(new System.Collections.Specialized
                .NameValueCollection { { "secret", "x" } }.Keys);
            session["secret"].Returns("value");

            var filler = new WebPipeline.EvidenceFiller(fakeData);
            filler.AddSessionToEvidence(session);

            fakeData.Received(1).AddEvidence("session.secret", "value");
            fakeData.Received(1).AddEvidence(
                "session.session", Arg.Any<object>());
            fakeData.DidNotReceive().AddEvidence("secret", Arg.Any<object>());
            fakeData.DidNotReceive().AddEvidence("session", Arg.Any<object>());
        }

        /// <summary>
        /// Where no element asks for the request line, none of it is added
        /// and none of it is worked out. This is what keeps the values out
        /// of every pipeline that holds no element needing them.
        /// </summary>
        [TestMethod]
        public void RequestLine_NotAddedWhenNotRequired()
        {
            var filter = Substitute.For<IEvidenceKeyFilter>();
            filter.Include(Arg.Any<string>()).Returns(false);
            var fakeData = Substitute.For<IFlowData>();
            fakeData.EvidenceKeyFilter.Returns(filter);
            var request = new System.Web.HttpRequest(
                string.Empty, "http://example.com/a", "q=1");

            var filler = new WebPipeline.EvidenceFiller(fakeData);
            filler.AddRequestLineToEvidence(request);

            fakeData.DidNotReceive().AddEvidence(
                Arg.Any<string>(), Arg.Any<object>());
        }

        /// <summary>
        /// A filter that wants the keys it is given, and keeps a list of
        /// what it was asked.
        /// </summary>
        private class RecordingFilter : IEvidenceKeyPrefixFilter
        {
            private readonly string[] _wanted;

            public List<string> Prefixes { get; } = new List<string>();
            public List<string> Names { get; } = new List<string>();
            public List<string> Keys { get; } = new List<string>();

            /// <summary>
            /// True to throw from both questions about a prefix.
            /// </summary>
            public bool PrefixThrows { get; set; }

            public RecordingFilter(params string[] wanted)
            {
                _wanted = wanted;
            }

            public bool MightIncludeAny(string prefix)
            {
                Prefixes.Add(prefix);
                if (PrefixThrows) { throw new FakeException("prefix"); }
                return _wanted.Any(w => w.StartsWith(prefix));
            }

            public bool MightInclude(string prefix, string name)
            {
                Names.Add(prefix + name);
                if (PrefixThrows) { throw new FakeException("name"); }
                return _wanted.Contains(prefix + name);
            }

            public bool Include(string key)
            {
                Keys.Add(key);
                return _wanted.Contains(key);
            }

            public int? Order(string key) => null;
        }

        private static IFlowData DataWith(IEvidenceKeyFilter filter)
        {
            var data = Substitute.For<IFlowData>();
            data.EvidenceKeyFilter.Returns(filter);
            return data;
        }

        /// <summary>
        /// Where no key that starts with the prefix is wanted, the filter is
        /// asked once and no value is read.
        /// </summary>
        [TestMethod]
        public void AddAll_PrefixNotWanted_NothingIsRead()
        {
            var filter = new RecordingFilter("header.wanted");
            var data = DataWith(filter);
            var read = new List<string>();

            var filler = new WebPipeline.EvidenceFiller(data);
            filler.CheckAndAddAll(
                "cookie.",
                new[] { "wanted", "other" },
                k => { read.Add(k); return k; });

            CollectionAssert.AreEqual(new[] { "cookie." }, filter.Prefixes);
            Assert.AreEqual(0, filter.Names.Count);
            Assert.AreEqual(0, filter.Keys.Count);
            Assert.AreEqual(0, read.Count);
            Assert.IsNull(filler.Errors);
            data.DidNotReceive().AddEvidence(
                Arg.Any<string>(), Arg.Any<object>());
        }

        /// <summary>
        /// Only a wanted key is built, and only its value is read.
        /// </summary>
        [TestMethod]
        public void AddAll_OnlyWantedKeysAreBuiltAndRead()
        {
            var filter = new RecordingFilter("header.wanted");
            var data = DataWith(filter);
            var read = new List<string>();

            var filler = new WebPipeline.EvidenceFiller(data);
            filler.CheckAndAddAll(
                "header.",
                new[] { "other", "wanted", "third" },
                k => { read.Add(k); return "value of " + k; });

            CollectionAssert.AreEqual(
                new[] { "header.wanted" }, filter.Keys);
            CollectionAssert.AreEqual(new[] { "wanted" }, read);
            data.Received(1).AddEvidence("header.wanted", "value of wanted");
            data.Received(1).AddEvidence(
                Arg.Any<string>(), Arg.Any<object>());
        }

        /// <summary>
        /// A filter that only has Include is asked about every key, and only
        /// the values it wants are read.
        /// </summary>
        [TestMethod]
        public void AddAll_FilterWithoutPrefixes_IsAskedAboutEveryKey()
        {
            var filter = Substitute.For<IEvidenceKeyFilter>();
            filter.Include(Arg.Any<string>())
                .Returns(x => (string)x[0] == "header.wanted");
            var data = DataWith(filter);
            var read = new List<string>();

            var filler = new WebPipeline.EvidenceFiller(data);
            filler.CheckAndAddAll(
                "header.",
                new[] { "other", "wanted" },
                k => { read.Add(k); return k; });

            filter.Received(1).Include("header.other");
            filter.Received(1).Include("header.wanted");
            CollectionAssert.AreEqual(new[] { "wanted" }, read);
            data.Received(1).AddEvidence("header.wanted", "wanted");
        }

        /// <summary>
        /// A filter that throws where it is asked about a prefix is asked
        /// about each key instead, so the evidence is the same and there is
        /// no error.
        /// </summary>
        [TestMethod]
        public void AddAll_PrefixQuestionThrows_EvidenceIsTheSame()
        {
            var filter = new RecordingFilter("header.wanted")
            {
                PrefixThrows = true
            };
            var data = DataWith(filter);

            var filler = new WebPipeline.EvidenceFiller(data);
            filler.CheckAndAddAll(
                "header.", new[] { "other", "wanted" }, k => k);

            CollectionAssert.AreEqual(
                new[] { "header.other", "header.wanted" }, filter.Keys);
            Assert.IsNull(filler.Errors);
            data.Received(1).AddEvidence("header.wanted", "wanted");
        }

        /// <summary>
        /// An error from the filter about one key is recorded, and the other
        /// keys are still added.
        /// </summary>
        [TestMethod]
        public void AddAll_IncludeThrows_ErrorRecordedAndOthersAdded()
        {
            var filter = Substitute.For<IEvidenceKeyFilter>();
            filter.Include(Arg.Any<string>()).Returns(x =>
            {
                if ((string)x[0] == "header.bad")
                {
                    throw new FakeException("bad");
                }
                return true;
            });
            var data = DataWith(filter);

            var filler = new WebPipeline.EvidenceFiller(data);
            filler.CheckAndAddAll(
                "header.", new[] { "one", "bad", "two" }, k => k);

            Assert.AreEqual(1, filler.Errors.Count);
            Assert.IsInstanceOfType<FakeException>(filler.Errors[0]);
            data.Received(1).AddEvidence("header.one", "one");
            data.Received(1).AddEvidence("header.two", "two");
            data.DidNotReceive().AddEvidence("header.bad", Arg.Any<object>());
        }

        /// <summary>
        /// Parameters are asked about by prefix and name too, one written
        /// with no '=' included.
        /// </summary>
        [TestMethod]
        public void Parameters_OnlyWantedKeysAreBuilt()
        {
            var filter = new RecordingFilter("query.wanted", "query.bare");
            var data = DataWith(filter);
            var parameters = new System.Collections.Specialized
                .NameValueCollection
            {
                { "wanted", "a" },
                { "other", "b" },
                { null, "bare" },
                { null, "unwanted" },
            };

            var filler = new WebPipeline.EvidenceFiller(data);
            filler.CheckAndAddParameters("query.", parameters);

            CollectionAssert.AreEquivalent(
                new[] { "query.wanted", "query.bare" }, filter.Keys);
            data.Received(1).AddEvidence("query.wanted", "a");
            data.Received(1).AddEvidence("query.bare", string.Empty);
            data.Received(2).AddEvidence(
                Arg.Any<string>(), Arg.Any<object>());
        }

        /// <summary>
        /// Where no parameter is wanted, no parameter's key is built.
        /// </summary>
        [TestMethod]
        public void Parameters_PrefixNotWanted_NoKeyIsBuilt()
        {
            var filter = new RecordingFilter("header.wanted");
            var data = DataWith(filter);

            var filler = new WebPipeline.EvidenceFiller(data);
            filler.CheckAndAddParameters(
                "query.",
                new System.Collections.Specialized.NameValueCollection
                {
                    { "wanted", "a" },
                    { null, "bare" },
                });

            Assert.AreEqual(0, filter.Names.Count);
            Assert.AreEqual(0, filter.Keys.Count);
        }

        /// <summary>
        /// Each session value is read as before, and only a wanted key is
        /// built.
        /// </summary>
        [TestMethod]
        public void Session_ValuesAreReadAndOnlyWantedKeysAreBuilt()
        {
            var filter = new RecordingFilter("session.wanted");
            var data = DataWith(filter);
            var session = Substitute.For<System.Web.HttpSessionStateBase>();
            session.Keys.Returns(new System.Collections.Specialized
                .NameValueCollection
                {
                    { "wanted", "x" },
                    { "other", "x" },
                }.Keys);
            session["wanted"].Returns("a");
            session["other"].Returns("b");

            var filler = new WebPipeline.EvidenceFiller(data);
            filler.AddSessionToEvidence(session);

            _ = session.Received(1)["wanted"];
            _ = session.Received(1)["other"];
            CollectionAssert.AreEquivalent(
                new[] { "session.session", "session.wanted" }, filter.Keys);
            data.Received(1).AddEvidence("session.wanted", "a");
        }
    }
}
