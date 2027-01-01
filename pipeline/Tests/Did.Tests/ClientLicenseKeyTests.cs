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

using FiftyOne.Did.Client;
using FiftyOne.Did.Model;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using static FiftyOne.Did.Tests.FodIdTestFactory;

namespace FiftyOne.Did.Tests
{
    /// <summary>
    /// The 51Did client and the Human Confidence client hide the License Key
    /// in their results and errors.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md">Specification</see>
    /// </summary>
    [TestClass]
    public class ClientLicenseKeyTests
    {
        private const string Key = "SECRET/A+B=KEY9";
        private const string DigitsKey = "1234567890123";
        private const string Endpoint = "https://cloud.example.test/api/v4/";
        private const string Sealed = "SEALEDresultQWERTY";

        private readonly FakeHttpHandler _handler = new FakeHttpHandler();
        private readonly FodIdTestFactory _factory = new FodIdTestFactory();

        /// <summary>
        /// Every call the two clients make to the cloud, by name.
        /// </summary>
        private Func<Task<object>> Call(
            string name, string key = Key, HttpClient? http = null)
        {
            var did = new DidClient(
                "resource", key, Endpoint, http ?? _handler.Client);
            var human = new HumanConfidenceClient(
                key, Endpoint, http ?? _handler.Client);
            var fodId = new FodId(_factory.SignedOwid(
                CanonicalPayload(),
                new DateTime(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc)));
            return name switch
            {
                "hc" => async () => await human.RedeemSealedResultAsync(Sealed),
                "redeem" => async () =>
                    await did.RedeemSealedResultAsync(fodId, Sealed),
                "verify" => async () => await did.VerifyDetailedAsync(fodId),
                _ => async () => await did.PublicKeysAsync(),
            };
        }

        private static readonly string[] Calls =
            { "hc", "redeem", "verify", "keys" };

        /// <summary>
        /// The key is hidden in the error, its causes, and what each prints.
        /// </summary>
        private static void AssertHoldsNoKey(Exception error)
        {
            for (var e = error; e is not null; e = e.InnerException)
            {
                AssertHoldsNoKey(e.Message);
                AssertHoldsNoKey(e.ToString());
            }
        }

        private static void AssertHoldsNoKey(string? text)
        {
            foreach (var part in new[] { "SECRET", "ECRET", "KEY9", DigitsKey })
            {
                Assert.IsFalse(text != null && text.Contains(
                    part, StringComparison.OrdinalIgnoreCase), text);
            }
        }

        /// <summary>
        /// No four characters of the key that follow each other are in the
        /// text, in any letter case.
        /// </summary>
        internal static void AssertKeyHidden(string key, string text)
        {
            for (var i = 0; i + 4 <= key.Length; i++)
            {
                Assert.IsFalse(text.Contains(
                    key.Substring(i, 4), StringComparison.OrdinalIgnoreCase),
                    text);
            }
        }

        /// <summary>
        /// The key is hidden whole in each error, whichever of its
        /// characters are escaped.
        /// </summary>
        [TestMethod]
        [DataRow("SECRET/A\\u002BB=KEY9")]
        [DataRow("\\u0053ECRET/A+B=KEY9")]
        [DataRow("SECRET\\/A\\u002BB=KEY9")]
        [DataRow("SECRET%2fA+B\\u003dKEY9")]
        [DataRow("SECRET/A\\\\u002BB=KEY9")]
        [DataRow("%53ECRET%2FA%2bB%3DKEY9")]
        public async Task EscapedKey_IsInNoError(string sent)
        {
            foreach (var name in Calls)
            {
                foreach (var (status, answer) in new[]
                {
                    (HttpStatusCode.BadRequest, "{\"errors\":[\"Refused KEY.\"]}"),
                    (HttpStatusCode.Forbidden, "{\"errors\":[\"Refused KEY.\"]}"),
                    (HttpStatusCode.Forbidden, "Refused KEY."),
                    (HttpStatusCode.Forbidden, "{\"KEY.\":\"Refused KEY.\"}"),
                })
                {
                    _handler.Enqueue(status, answer.Replace("KEY.", sent + "."));

                    var error = await Assert.ThrowsAsync<Exception>(Call(name));

                    StringAssert.Contains(error.Message, "Refused [hidden].");
                    AssertHoldsNoKey(error);
                }
            }
        }

        /// <summary>
        /// The error is the same for every sealed result, and every
        /// transaction, that overlaps the key.
        /// </summary>
        [TestMethod]
        [DataRow("SECRET/A+B=KEY9")]
        [DataRow("\\u0053ECRET\\/A\\u002BB=KEY\\u0039")]
        public async Task ValuesOverlapTheKey_SameError(string sent)
        {
            const string Before = "The key is ";
            const string After = " for this account";
            var fodId = new FodId(_factory.SignedOwid(CanonicalPayload(),
                new DateTime(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc)));
            using var did = new DidClient(
                "resource", Key, Endpoint, _handler.Client);
            using var human = new HumanConfidenceClient(
                Key, Endpoint, _handler.Client);
            var errors = new HashSet<string>();
            for (var n = 1; n <= Key.Length; n++)
            {
                foreach (var value in new[]
                {
                    Before + Key[..n],
                    Before + Key[..(n - 1)] + "?",
                    Key[^n..] + After,
                    "?" + Key[^n..][1..] + After,
                })
                {
                    foreach (var form in new[]
                    {
                        value,
                        Uri.EscapeDataString(value),
                        string.Concat(value.Select(c => $"\\u{(int)c:x4}")),
                    })
                    {
                        foreach (var call in new Func<Task>[]
                        {
                            () => human.RedeemSealedResultAsync(form, "none"),
                            () => human.RedeemSealedResultAsync("none", form),
                            () => did.RedeemSealedResultAsync(fodId, form),
                        })
                        {
                            _handler.Enqueue(HttpStatusCode.Forbidden,
                                "Refused. " + Before + sent + After);
                            var error = await Assert.ThrowsAsync<Exception>(call);
                            errors.Add(error.Message[
                                error.Message.IndexOf("Refused")..]);
                        }
                    }
                }
            }
            foreach (var error in errors)
            {
                AssertKeyHidden(Key, error);
            }
            Assert.AreEqual(
                "Refused. The key is [hidden] for this account",
                errors.Single());
        }

        /// <summary>
        /// A key of digits only is hidden in an error, and another number
        /// keeps its digits.
        /// </summary>
        [TestMethod]
        public async Task NumberInAnErrorsList_KeyHidden()
        {
            foreach (var name in Calls)
            {
                _handler.Enqueue(HttpStatusCode.BadRequest,
                    "{\"errors\":[" + DigitsKey + ",1.50]}");

                var error = await Assert.ThrowsAsync<Exception>(
                    Call(name, DigitsKey));

                StringAssert.Contains(error.Message, "[hidden]");
                StringAssert.Contains(error.Message, "1.50");
                AssertHoldsNoKey(error);
            }
        }

        /// <summary>
        /// No field of a result holds the key, the raw body included, and
        /// neither does what a result prints.
        /// </summary>
        [TestMethod]
        [DataRow("SECRET/A+B=KEY9")]
        [DataRow("\\u0053ECRET\\/A\\u002BB=KEY9")]
        [DataRow("SECRET%2fA+B\\u003dKEY9")]
        public async Task Result_KeyHidden(string sent)
        {
            const string answer = "{ \"valid\":true,\"signature\":\"KEY\"," +
                "\"context\":\"KEY\",\"status\":\"KEY\"," +
                "\"humanConfidence\":\"KEY\"," +
                "\"humanConfidenceNullReason\":\"Not with KEY.\"," +
                "\"factors\":{\"KEY\":\"KEY\"},\"KEY\":[\"a\\/b\", 1.50] }";
            foreach (var name in new[] { "hc", "redeem", "verify" })
            {
                foreach (var status in name == "verify"
                    ? new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest }
                    : new[] { HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable })
                {
                    _handler.Enqueue(status, answer.Replace("KEY", sent));

                    var result = await Call(name)();

                    var fields = result.GetType().GetProperties()
                        .ToDictionary(p => p.Name, p => p.GetValue(result));
                    Assert.AreEqual(
                        answer.Replace("KEY", "[hidden]"), fields["Raw"]);
                    AssertHoldsNoKey(result.ToString());
                    foreach (var value in fields.Values)
                    {
                        AssertHoldsNoKey(value?.ToString());
                    }
                    if (fields.TryGetValue("Factors", out var factors) &&
                        factors is IReadOnlyDictionary<string, FactorOutcome> named)
                    {
                        Assert.AreEqual("[hidden]", named.Keys.Single());
                    }
                }
            }
        }

        /// <summary>
        /// A key of digits only is hidden where it is a whole number, and an
        /// answer without the key keeps every byte.
        /// </summary>
        [TestMethod]
        [DataRow("{\"valid\":true,\"status\":\"x\",\"id\":" + DigitsKey + "}",
            "{\"valid\":true,\"status\":\"x\",\"id\":\"[hidden]\"}")]
        [DataRow("{ \"valid\" : true, \"status\":\"\\u0078\\/\",\"id\":9"
            + DigitsKey + ", \"n\":[1.50,-0,1E+2,null] }\n", null)]
        public async Task NumberInAResult_HiddenOnlyWhereItIsTheKey(
            string answer, string? expected)
        {
            foreach (var name in new[] { "hc", "redeem", "verify" })
            {
                _handler.Enqueue(HttpStatusCode.OK, answer);

                var result = await Call(name, DigitsKey)();

                Assert.AreEqual(expected ?? answer,
                    result.GetType().GetProperty("Raw")!.GetValue(result));
            }
        }

        /// <summary>
        /// A list of public keys that cannot be read gives an error that
        /// does not hold the License Key.
        /// </summary>
        [TestMethod]
        [DataRow("{\"a\":\"KEY\"}")]
        [DataRow("[{\"publicKey\":\"KEY\"}]")]
        [DataRow("[{\"publicKey\":\"p\",\"startsAt\":\"KEY\"}]")]
        [DataRow("[{\"publicKey\":\"KEY\",\"startsAt\":\"2026-01-02\","
            + "\"endsAt\":\"2026-01-01\"}]")]
        [DataRow("Not JSON KEY")]
        public async Task PublicKeyListNotRead_KeyIsInNoError(string answer)
        {
            foreach (var sent in new[] { Key, "\\u0053ECRET/A\\u002BB=KEY9" })
            {
                _handler.Enqueue(
                    HttpStatusCode.OK, answer.Replace("KEY", sent));

                AssertHoldsNoKey(
                    await Assert.ThrowsAsync<Exception>(Call("keys")));
            }
        }

        /// <summary>
        /// An exception as an HTTP library gives one, with no constructor
        /// that takes a message and a cause.
        /// </summary>
        private sealed class LibraryException : Exception
        {
            public LibraryException(
                HttpRequestMessage request, string text, Exception cause)
                : base("Failed " + text, cause)
            {
                Request = request;
                Response = new HttpResponseMessage(HttpStatusCode.BadGateway)
                {
                    RequestMessage = request,
                };
                Data["body"] = "license=" + text;
                Data["status"] = 502;
                Data["request"] = request;
            }

            public HttpStatusCode StatusCode => Response.StatusCode;
            public int Code { get; } = 4;
            public HttpRequestMessage Request { get; }
            public HttpResponseMessage Response { get; }
        }

        private static IEnumerable<Exception> Failures(string text)
        {
            var cause = new IOException("Cause " + text);
            yield return new HttpRequestException(
                "Failed " + text, null, HttpStatusCode.BadGateway);
            yield return new HttpRequestException(
                "Failed", cause, HttpStatusCode.BadGateway);
            yield return new IOException("Failed " + text, cause);
            yield return new TaskCanceledException(
                "Failed " + text, new TimeoutException("Slow " + text));
            yield return new OperationCanceledException("Failed", cause);
            yield return new TimeoutException("Failed " + text);
            yield return new AggregateException(
                "Failed", new Exception("One"), cause);
        }

        /// <summary>
        /// A client whose own send fails before it gives a task.
        /// </summary>
        private sealed class ThrowingClient : HttpClient
        {
            private readonly Exception _failure;

            public ThrowingClient(Exception failure) => _failure = failure;

            public override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
                => throw _failure;
        }

        /// <summary>
        /// A client that gives an answer whose body cannot be read.
        /// </summary>
        private sealed class BrokenBodyClient : HttpClient
        {
            private readonly Exception _failure;

            public BrokenBodyClient(Exception failure) => _failure = failure;

            public override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(new HttpResponseMessage
                {
                    Content = new BrokenContent(_failure),
                });
        }

        private sealed class BrokenContent : HttpContent
        {
            private readonly Exception _failure;

            public BrokenContent(Exception failure) => _failure = failure;

            protected override Task SerializeToStreamAsync(
                Stream stream, TransportContext? context) =>
                Task.FromException(_failure);

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        /// <summary>
        /// The message of an exception is in the field that is set to change
        /// it, on every version of .NET the tests run on.
        /// </summary>
        [TestMethod]
        public void MessageOfAnException_IsInTheFieldThatIsSet()
        {
            var field = typeof(Exception).GetField(
                "_message",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);

            Assert.IsNotNull(field);
            Assert.AreEqual("said", field.GetValue(new Exception("said")));
        }

        /// <summary>
        /// The key is hidden in the message of the error, whether the
        /// transport throws at once, later, or while the body is read. An
        /// exception thrown at once reaches the caller as the same object.
        /// </summary>
        [TestMethod]
        [DataRow(Key)]
        [DataRow("SECRET%2FA%2BB%3DKEY9")]
        public async Task TransportFailure_KeyHiddenInItsMessage(string sent)
        {
            foreach (var name in Calls)
            {
                foreach (var way in new[] { "later", "at once", "body" })
                {
                    foreach (var failure in Failures(sent))
                    {
                        var cause = failure.InnerException;
                        var causeText = cause?.Message;
                        _handler.EnqueueFailure(failure);
                        var http = way == "later" ? _handler.Client
                            : way == "body" ? new BrokenBodyClient(failure)
                            : new ThrowingClient(failure);

                        var error = await Assert.ThrowsAsync<Exception>(
                            Call(name, Key, http));

                        // HttpClient and HttpContent make some again.
                        if (way == "at once")
                        {
                            Assert.AreSame(failure, error);
                            StringAssert.StartsWith(error.Message, "Failed");
                        }
                        if (error is AggregateException == false)
                        {
                            AssertHoldsNoKey(error.Message);
                        }
                        Assert.AreSame(cause, failure.InnerException);
                        Assert.AreEqual(causeText, cause?.Message);
                    }
                }
            }
        }

        /// <summary>
        /// An exception of the caller's transport reaches the caller as the
        /// same object. The key and then the sealed result are hidden in its
        /// message, and everything else it holds is as it was.
        /// </summary>
        [TestMethod]
        [DataRow(Key, "SEALEDresult", "Failed [hidden]")]
        [DataRow(Key, "KEY9", "Failed [hidden]")]
        [DataRow(Key + " at 4", "KEY9 at", "Failed [hidden] at 4")]
        [DataRow(Key, "e", "Fail[hidden]d [hidden]")]
        [DataRow(Key, "Failed", "[hidden] [hidden]")]
        [DataRow("SEALEDresult", "SEALEDresult", "Failed [hidden]")]
        [DataRow("at 4", "e", "Fail[hidden]d at 4")]
        [DataRow("at 4", "4", "Failed at [hidden]")]
        public async Task TransportFailureOfALibrary_IsTheSameObject(
            string text, string sealedResult, string message)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post, "https://cloud.example.test/4");
            var cause = new System.Net.Sockets.SocketException(10054);
            var code = cause.SocketErrorCode;
            var failure = new LibraryException(request, text, cause);
            using var client = new HumanConfidenceClient(
                Key, Endpoint, new ThrowingClient(failure));

            var error = await Assert.ThrowsExactlyAsync<LibraryException>(
                () => client.RedeemSealedResultAsync(
                    sealedResult, sealedResult));

            Assert.AreSame(failure, error);
            Assert.AreEqual(message, error.Message);
            Assert.AreSame(cause, error.InnerException);
            Assert.AreEqual(code, cause.SocketErrorCode);
            Assert.AreEqual(HttpStatusCode.BadGateway, error.StatusCode);
            Assert.AreEqual(4, error.Code);
            Assert.AreSame(request, error.Request);
            Assert.AreSame(request, error.Response.RequestMessage);
            Assert.AreSame(request, error.Data["request"]);
            Assert.AreEqual(502, error.Data["status"]);
            Assert.AreEqual("license=" + text, error.Data["body"]);
            StringAssert.Contains(error.StackTrace, nameof(ThrowingClient));
        }

        /// <summary>
        /// The sealed result and the transaction are hidden in the message of
        /// the exception both clients give, whether the transport throws at
        /// once, later, or while the body is read.
        /// </summary>
        [TestMethod]
        [DataRow("SEALED/result+77 TRANSaction/88")]
        [DataRow("SEALED%2Fresult%2B77&TRANSaction%2F88")]
        public async Task TransportFailure_RedeemedValuesHidden(string sent)
        {
            var fodId = new FodId(_factory.SignedOwid(
                CanonicalPayload(),
                new DateTime(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc)));
            foreach (var way in new[] { "later", "at once", "body" })
            {
                foreach (var human in new[] { true, false })
                {
                    foreach (var failure in Failures(sent))
                    {
                        _handler.EnqueueFailure(failure);
                        var http = way == "later" ? _handler.Client
                            : way == "body" ? new BrokenBodyClient(failure)
                            : new ThrowingClient(failure);

                        var error = await Assert.ThrowsAsync<Exception>(
                            async () =>
                            {
                                if (human)
                                {
                                    await new HumanConfidenceClient(
                                        Key, Endpoint, http)
                                        .RedeemSealedResultAsync(
                                            "SEALED/result+77",
                                            "TRANSaction/88");
                                }
                                else
                                {
                                    await new DidClient(
                                        "resource", Key, Endpoint, http)
                                        .RedeemSealedResultAsync(
                                            fodId,
                                            "SEALED/result+77",
                                            "TRANSaction/88");
                                }
                            });

                        if (way == "at once")
                        {
                            Assert.AreSame(failure, error);
                        }
                        if (error is AggregateException == false)
                        {
                            foreach (var part in new[]
                                { "SEALED", "77", "TRANS", "88" })
                            {
                                Assert.DoesNotContain(part, error.Message);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// The message of an exception given again is the same, and what
        /// replaced a value stays as it is.
        /// </summary>
        [TestMethod]
        public async Task SameExceptionAgain_MessageStays()
        {
            var failure = new HttpRequestException("Failed " + Key + "e");
            using var client = new HumanConfidenceClient(
                Key, Endpoint, new ThrowingClient(failure));
            for (var i = 0; i < 3; i++)
            {
                Assert.AreSame(failure,
                    await Assert.ThrowsExactlyAsync<HttpRequestException>(
                        () => client.RedeemSealedResultAsync("e")));
                Assert.AreEqual("Fail[hidden]d [hidden]", failure.Message);
            }
        }

        /// <summary>
        /// An exception with a message and data of its own, which raise an
        /// error when they are read.
        /// </summary>
        private sealed class UnreadableException : Exception
        {
            public override string Message =>
                throw new InvalidOperationException("Message was read");

            public override System.Collections.IDictionary Data =>
                throw new InvalidOperationException("Data was read");

            public override string ToString() =>
                throw new InvalidOperationException("ToString was called");
        }

        /// <summary>
        /// An exception of the caller's transport that cannot be read is the
        /// same object when it reaches the caller.
        /// </summary>
        [TestMethod]
        public async Task TransportFailureThatCannotBeRead_IsTheSameObject()
        {
            foreach (var name in Calls)
            {
                var failure = new UnreadableException();
                Exception? error = null;
                try
                {
                    await Call(name, Key, new ThrowingClient(failure))();
                }
                catch (UnreadableException e)
                {
                    error = e;
                }

                Assert.AreSame(failure, error);
            }
        }

        /// <summary>
        /// The caller can still tell which token canceled the call.
        /// </summary>
        [TestMethod]
        public async Task Cancellation_TokenKept()
        {
            using var source = new CancellationTokenSource();
            foreach (var failure in new[]
            {
                new OperationCanceledException(Key, source.Token),
                new TaskCanceledException(Key, null, source.Token),
            })
            {
                var error = await Assert.ThrowsAsync<OperationCanceledException>(
                    Call("hc", Key, new ThrowingClient(failure)));

                Assert.AreSame(failure, error);
                Assert.AreEqual("[hidden]", error.Message);
                Assert.AreEqual(source.Token, error.CancellationToken);
            }
        }

        /// <summary>
        /// An exception of the caller's transport without the key is the
        /// same object when it reaches the caller.
        /// </summary>
        [TestMethod]
        public async Task TransportFailureWithoutTheKey_IsTheSameObject()
        {
            foreach (var name in Calls)
            {
                foreach (var failure in Failures("refused"))
                {
                    Assert.AreSame(failure, await Assert.ThrowsAsync<Exception>(
                        Call(name, Key, new ThrowingClient(failure))));
                }
            }
        }

        /// <summary>
        /// A client does not print its key.
        /// </summary>
        [TestMethod]
        public void Client_PrintsNoKey()
        {
            using var did = new DidClient(
                "resource", Key, Endpoint, _handler.Client);
            using var human = new HumanConfidenceClient(
                Key, Endpoint, _handler.Client);

            AssertHoldsNoKey(did.ToString());
            AssertHoldsNoKey(human.ToString());
        }

        /// <summary>
        /// The key is hidden in a text with escapes after it.
        /// </summary>
        [TestMethod]
        [DataRow("\\u0061")]
        [DataRow("%61")]
        [DataRow("\\\\")]
        [DataRow("%F0")]
        public async Task EscapesAfterTheKey_KeyHidden(string part)
        {
            var sealedResult = new string('a', 100) + "b"
                + new string('a', 100);
            _handler.Enqueue(HttpStatusCode.Forbidden,
                "Refused " + Key + " "
                + string.Concat(Enumerable.Repeat(part, 500)));
            using var client = new HumanConfidenceClient(
                Key, Endpoint, _handler.Client);

            var error = await Assert.ThrowsAsync<Exception>(
                () => client.RedeemSealedResultAsync(sealedResult));

            StringAssert.Contains(error.Message, "Refused [hidden] ");
        }

        /// <summary>
        /// A value of repeated letters is hidden with the key.
        /// </summary>
        [TestMethod]
        [DataRow("a", 100, "b", 100, 800)]
        [DataRow("a", 1, "b", 200, 800)]
        [DataRow("a", 200, "b", 0, 800)]
        [DataRow("ab", 100, "a", 0, 100)]
        public void RepeatedLetters_Hidden(
            string part, int before, string middle, int after, int run)
        {
            string Repeat(int count) =>
                string.Concat(Enumerable.Repeat(part, count));
            var value = Repeat(before) + middle + Repeat(after);
            var text = $"Refused {Key} and {value} {Repeat(run)}";

            var hidden = CloudCall.Hide(text, new[] { Key }, new[] { value });

            Assert.AreEqual(
                "Refused [hidden] and [hidden] " + Repeat(run), hidden);
        }

        /// <summary>
        /// A text that is all escapes is hidden whole where it is made of the
        /// value, and stays as it is for any other value.
        /// </summary>
        [TestMethod]
        [DataRow("\\u0061", "aa")]
        [DataRow("%61", "aa")]
        [DataRow("\\\\", "\\\\")]
        [DataRow("%F0", "\u00f0")]
        public void Escapes_EveryCharacter(string part, string found)
        {
            var half = new string('a', 100);
            var text = string.Concat(Enumerable.Repeat(part, 500));
            foreach (var value in new[]
                { half + "b" + half, "aa", "\\\\", "\u00f0" })
            {
                Assert.AreEqual(
                    value == found ? "[hidden]" : text,
                    CloudCall.Hide(text, new[] { Key }, new[] { value }));
            }
        }

        /// <summary>
        /// The key and the sealed result are hidden in an error made from a
        /// list of strings.
        /// </summary>
        [TestMethod]
        public void ListOfStrings_KeyHidden()
        {
            var value = new string('b', 100);
            var entries = Enumerable.Range(0, 20)
                .Select(i => $"entry {i}").ToList();
            var body = "{\"errors\":[\"" + string.Join(
                "\",\"", entries.Append(Key).Append(value)) + "\"]}";

            var message = Assert.ThrowsExactly<ArgumentException>(() =>
                CloudCall.CheckRedeemAnswer(
                    HttpStatusCode.BadRequest, body, "redeem", "none",
                    "sealedResult", new[] { Key }, new[] { value, "none" }))
                .Message;

            AssertHoldsNoKey(message);
            StringAssert.StartsWith(
                message, string.Join(" ", entries) + " [hidden] [hidden]");
        }

        /// <summary>
        /// What replaces the key is not searched for the sealed result.
        /// </summary>
        [TestMethod]
        [DataRow("hidden")]
        [DataRow("[")]
        [DataRow("n]")]
        public async Task SealedResultInTheReplacement_ReplacedOnce(
            string sealedResult)
        {
            var fodId = new FodId(_factory.SignedOwid(CanonicalPayload(),
                new DateTime(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc)));
            using var did = new DidClient(
                "resource", Key, Endpoint, _handler.Client);
            using var human = new HumanConfidenceClient(
                Key, Endpoint, _handler.Client);
            foreach (var call in new Func<Task>[]
            {
                () => human.RedeemSealedResultAsync(sealedResult),
                () => did.RedeemSealedResultAsync(fodId, sealedResult),
            })
            {
                foreach (var status in new[]
                {
                    HttpStatusCode.BadRequest, HttpStatusCode.Forbidden,
                })
                {
                    _handler.Enqueue(status, "Refused " + Key + " here");

                    var error = await Assert.ThrowsAsync<Exception>(call);

                    AssertKeyHidden(Key, error.Message);
                    StringAssert.Contains(
                        error.Message, "Refused [hidden] here");
                }
            }
        }

        /// <summary>
        /// A key percent encoded as UTF-8, or as a form writes a space, is
        /// hidden whole.
        /// </summary>
        [TestMethod]
        [DataRow("a k\u00e9y %f0%9f%98%80z b")]
        [DataRow("a K%C3%A9Y+%F0%9f%98%80Z b")]
        [DataRow("a k\\u00e9y\\u0020\\ud83d\\ude00z b")]
        [DataRow("a k\\u0025C3%a9y\\u002B\ud83d\ude00z b")]
        public void OtherCharacters_KeyHidden(string text)
        {
            Assert.AreEqual("a [hidden] b", CloudCall.Hide(
                text, new[] { "k\u00e9y \ud83d\ude00z" }));
        }

        /// <summary>
        /// A key with a quote mark and a backslash is hidden in a text that is
        /// not JSON.
        /// </summary>
        [TestMethod]
        [DataRow("KEY")]
        [DataRow("{\"a\":\"KEY")]
        [DataRow("\"KEY\"}")]
        [DataRow("'KEY")]
        public void KeyWithAQuote_KeyHidden(string text)
        {
            const string QuoteKey = "AB12\"CD34\\";
            Assert.AreEqual(text.Replace("KEY", "[hidden]"),
                CloudCall.HideInJson(
                    text.Replace("KEY", QuoteKey), new[] { QuoteKey }));
        }

        /// <summary>
        /// Values of one letter, values that overlap, and values that start
        /// at the same places are hidden, as is one letter in a text that is
        /// all escapes.
        /// </summary>
        [TestMethod]
        [DataRow("letters")]
        [DataRow("escapes")]
        [DataRow("overlap")]
        [DataRow("starts")]
        public void Search_KindsOfValue(string kind)
        {
            const string letters = "abcdefghijklmnopqrstuvwxyz";
            string Repeat(string part, int count) =>
                string.Concat(Enumerable.Repeat(part, count));
            var one = new List<string>();
            for (var i = 0; i < 9; i++)
            {
                one.Add(i % 2 == 0 ? "a" : "A");
            }
            var (text, values, expected) = kind switch
            {
                "letters" => (
                    Repeat("a", 1000) + "\\%+", one, "[hidden]\\%+"),
                "escapes" => (Repeat("%61", 700), one, "[hidden]"),
                "overlap" => (
                    Repeat("abcdefghij", 100),
                    Enumerable.Range(0, 9)
                        .Select(i => "abcdefghijab".Substring(i, 3)).ToList(),
                    "[hidden]"),
                _ => (
                    Repeat(letters + "-", 37),
                    Enumerable.Range(1, letters.Length)
                        .Select(length => letters.Substring(0, length)).ToList(),
                    Repeat("[hidden]-", 37)),
            };

            Assert.AreEqual(expected, TextReading.Replace(
                text, new[] { "0" }, values, "[hidden]"));
        }

        /// <summary>
        /// A value is hidden in a text with an escape in it, and a text whose
        /// marks are no escapes stays as it is.
        /// </summary>
        [TestMethod]
        [DataRow("a\\%+", "a\\%+")]
        [DataRow("a%62", "[hidden]")]
        [DataRow("a\\u0062", "[hidden]")]
        [DataRow("\\u\\u0061b", "\\u[hidden]")]
        public void Search_Readings(string text, string expected)
        {
            Assert.AreEqual(expected, CloudCall.Hide(text, new[] { "ab" }));
        }

        /// <summary>
        /// The null reason a redemption gives has the sealed result, the
        /// transaction, and the License Key left out, however each is
        /// written. Every other value stays as it came.
        /// </summary>
        [TestMethod]
        [DataRow("")]
        [DataRow(", " + Key)]
        public async Task ValuesOfTheCall_NotInTheNullReason(string more)
        {
            const string sealedResult = "SEALED/a+b=77";
            const string transaction = "TRANSACTION-55";
            const string answer = "{\"signature\":\"verified\","
                + "\"context\":\"" + transaction + "\",\"status\":\"success\","
                + "\"other\":[\"" + transaction + "\"],"
                + "\"humanConfidenceNullReason\":\"No REASON.\"}";
            var fodId = new FodId(_factory.SignedOwid(
                CanonicalPayload(),
                new DateTime(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc)));
            using var client = new DidClient(
                "resource", Key, Endpoint, _handler.Client);
            _handler.Enqueue(HttpStatusCode.OK, answer.Replace("REASON",
                "SEALED\\/a\\u002Bb=77, SEALED%2Fa%2Bb%3D77, " + transaction
                + more));

            var redeemed = await client.RedeemSealedResultAsync(
                fodId, sealedResult, transaction);

            var reason = "[hidden], [hidden], [hidden]"
                + more.Replace(Key, "[hidden]");
            Assert.AreEqual(
                "No " + reason + ".", redeemed.HumanConfidenceNullReason);
            Assert.AreEqual(answer.Replace("REASON", reason), redeemed.Raw);

            _handler.Enqueue(HttpStatusCode.ServiceUnavailable,
                answer.Replace("REASON", transaction + more));
            var unconfirmed = await client.RedeemSealedResultAsync(
                fodId, sealedResult, transaction);
            Assert.AreEqual(answer.Replace("REASON",
                "[hidden]" + more.Replace(Key, "[hidden]")), unconfirmed.Raw);
        }
    }
}
