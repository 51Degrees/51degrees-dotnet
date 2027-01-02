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

#if NETSTANDARD2_0
using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// Sends the element's own HTTPS GET requests in the .NET Standard 2.0
    /// build, which .NET Framework loads. It connects through
    /// <see cref="CheckedConnector"/>. TLS is authenticated against the host name, with
    /// the system's validation of the certificate chain, and a certificate
    /// whose name doesn't match is refused. A redirect is returned as it
    /// is, never followed, as the element's client in the other build
    /// does. Each request has a connection of its own, and the token the
    /// request is sent with ends it, from the connection to the last byte
    /// of the body.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/pipeline-elements/agent-signature-element.md?plain=1#L621-L633">Specification</see>
    /// </summary>
    internal sealed class CheckedHttpHandler : HttpMessageHandler
    {
        /// <summary>
        /// The most bytes read of a response's status line and headers, as
        /// the client in the other build reads by default.
        /// </summary>
        internal const int MaxResponseHeaderBytes = 64 * 1024;

        /// <summary>
        /// The longest line read of a chunked body's size line or trailer.
        /// </summary>
        private const int MaxChunkLineBytes = 1024;

        /// <summary>
        /// TLS 1.3, which the .NET Standard 2.0 surface doesn't name.
        /// </summary>
        private const SslProtocols Tls13 = (SslProtocols)12288;

        /// <summary>
        /// The TLS versions the handler asks for. Other runtimes are asked
        /// for TLS 1.2 and 1.3, as the element's client in the other build
        /// is. .NET Framework refuses SslProtocols.None, which lets the
        /// system choose, and takes TLS 1.3 only where Windows offers it, so
        /// there the handler asks for TLS 1.2 alone, and a key directory
        /// that takes only TLS 1.3 is not fetched.
        /// </summary>
        internal static SslProtocols Protocols { get; } =
            RuntimeInformation.FrameworkDescription.StartsWith(
                ".NET Framework", StringComparison.Ordinal)
                ? SslProtocols.Tls12
                : SslProtocols.Tls12 | Tls13;

        private readonly CheckedConnector _connector;
        private readonly RemoteCertificateValidationCallback _validate;

        /// <summary>
        /// Make a handler that connects through the connector.
        /// </summary>
        /// <param name="connector">The connector.</param>
        public CheckedHttpHandler(CheckedConnector connector)
            : this(connector, AcceptsOnlyAValidCertificate)
        {
        }

        /// <summary>
        /// Make a handler that connects through the connector and checks
        /// each certificate with the callback given.
        /// </summary>
        /// <param name="connector">The connector.</param>
        /// <param name="validate">Decides whether a certificate is taken.</param>
        internal CheckedHttpHandler(
            CheckedConnector connector,
            RemoteCertificateValidationCallback validate)
        {
            _connector = connector;
            _validate = validate;
        }

        /// <summary>
        /// Takes a certificate only where the system found nothing wrong
        /// with it: its chain validates, and its name is the host's.
        /// </summary>
        internal static bool AcceptsOnlyAValidCertificate(
            object sender,
            X509Certificate certificate,
            X509Chain chain,
            SslPolicyErrors errors) =>
            errors == SslPolicyErrors.None;

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var uri = request.RequestUri;
            if (request.Method != HttpMethod.Get ||
                uri == null ||
                string.Equals(
                    uri.Scheme,
                    Uri.UriSchemeHttps,
                    StringComparison.OrdinalIgnoreCase) == false)
            {
                throw new HttpRequestException(
                    "Only an HTTPS GET request is sent.");
            }
            var host = uri.IdnHost;
            var connection = new Connection();
            var registration = cancellationToken.Register(connection.Dispose);
            try
            {
                connection.Network = await _connector
                    .ConnectAsync(
                        host,
                        uri.Port,
                        cancellationToken,
                        request as FetchRequest)
                    .ConfigureAwait(false);
                // A cancel that came before the stream was held closed
                // nothing, so it is checked again now.
                cancellationToken.ThrowIfCancellationRequested();
                connection.Tls = new SslStream(
                    connection.Network, false, _validate);
                cancellationToken.ThrowIfCancellationRequested();
                await connection.Tls.AuthenticateAsClientAsync(
                        host, null, Protocols, false)
                    .ConfigureAwait(false);
                var head = Head(request, uri);
                await connection.Tls
                    .WriteAsync(head, 0, head.Length, cancellationToken)
                    .ConfigureAwait(false);
                await connection.Tls.FlushAsync(cancellationToken)
                    .ConfigureAwait(false);
                var reader = new Reader(connection.Tls);
                var response = await ReadResponseAsync(
                        reader, request, connection, registration,
                        cancellationToken)
                    .ConfigureAwait(false);
                return response;
            }
            catch (Exception exception) when (
                exception is OperationCanceledException == false &&
                cancellationToken.IsCancellationRequested)
            {
                registration.Dispose();
                connection.Dispose();
                throw new OperationCanceledException(cancellationToken);
            }
            catch (AuthenticationException exception)
            {
                registration.Dispose();
                connection.Dispose();
                throw new HttpRequestException(exception.Message, exception);
            }
            catch
            {
                registration.Dispose();
                connection.Dispose();
                throw;
            }
        }

        /// <summary>
        /// The request line and headers. The connection is closed after the
        /// response.
        /// </summary>
        private static byte[] Head(HttpRequestMessage request, Uri uri)
        {
            var text = new StringBuilder();
            text.Append("GET ").Append(uri.PathAndQuery).Append(" HTTP/1.1\r\n");
            // Uri.Host keeps the brackets of an IPv6 address, as the header
            // needs them.
            var name = uri.HostNameType == UriHostNameType.IPv6
                ? uri.Host
                : uri.IdnHost;
            text.Append("Host: ").Append(
                uri.IsDefaultPort ? name : name + ":" +
                    uri.Port.ToString(CultureInfo.InvariantCulture))
                .Append("\r\n");
            foreach (var header in request.Headers)
            {
                if (string.Equals(header.Key, "Host",
                        StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(header.Key, "Connection",
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                text.Append(header.Key).Append(": ")
                    .Append(string.Join(", ", header.Value)).Append("\r\n");
            }
            text.Append("Connection: close\r\n\r\n");
            return Encoding.ASCII.GetBytes(text.ToString());
        }

        private static async Task<HttpResponseMessage> ReadResponseAsync(
            Reader reader,
            HttpRequestMessage request,
            Connection connection,
            CancellationTokenRegistration registration,
            CancellationToken token)
        {
            var budget = MaxResponseHeaderBytes;
            while (true)
            {
                var status = await reader.ReadLineAsync(budget, token)
                    .ConfigureAwait(false);
                budget -= status.Length + 2;
                var parts = status.Split(new[] { ' ' }, 3);
                if (parts.Length < 2 ||
                    parts[0].StartsWith("HTTP/1.", StringComparison.Ordinal) == false ||
                    int.TryParse(parts[1], NumberStyles.None,
                        CultureInfo.InvariantCulture, out var code) == false ||
                    code < 100 || code > 999)
                {
                    throw new HttpRequestException(
                        "The response's status line could not be read.");
                }
                var response = new HttpResponseMessage((HttpStatusCode)code)
                {
                    RequestMessage = request,
                    ReasonPhrase = parts.Length > 2 ? parts[2] : string.Empty,
                    Version = parts[0] == "HTTP/1.0"
                        ? new Version(1, 0)
                        : new Version(1, 1),
                };
                var content = new StreamContent(Stream.Null);
                string transferEncoding = null;
                long? length = null;
                while (true)
                {
                    var line = await reader.ReadLineAsync(budget, token)
                        .ConfigureAwait(false);
                    budget -= line.Length + 2;
                    if (line.Length == 0)
                    {
                        break;
                    }
                    var colon = line.IndexOf(':');
                    if (colon <= 0)
                    {
                        throw new HttpRequestException(
                            "A response header could not be read.");
                    }
                    var name = line.Substring(0, colon).Trim();
                    // RFC 9110 section 5.6.3 has only the space and the
                    // tab as white space around a value.
                    var value = line.Substring(colon + 1).Trim(' ', '\t');
                    if (string.Equals(name, "Transfer-Encoding",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        transferEncoding = value;
                    }
                    else if (string.Equals(name, "Content-Length",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        if (long.TryParse(value, NumberStyles.None,
                            CultureInfo.InvariantCulture, out var parsed) == false)
                        {
                            throw new HttpRequestException(
                                "The response's Content-Length could not be read.");
                        }
                        length = parsed;
                    }
                    if (response.Headers.TryAddWithoutValidation(name, value) == false)
                    {
                        content.Headers.TryAddWithoutValidation(name, value);
                    }
                }
                // An informational response is followed by the real one.
                if (code >= 100 && code < 200)
                {
                    content.Dispose();
                    response.Dispose();
                    continue;
                }
                Body body;
                if (code == 204 || code == 304)
                {
                    body = Body.Fixed(reader, 0);
                }
                else if (transferEncoding != null &&
                    transferEncoding.IndexOf("chunked",
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    body = Body.Chunked(reader);
                }
                else if (length.HasValue)
                {
                    body = Body.Fixed(reader, length.Value);
                }
                else
                {
                    body = Body.ToClose(reader);
                }
                body.Owner = connection;
                body.Registration = registration;
                var headers = content.Headers;
                response.Content = new StreamContent(body);
                foreach (var header in headers)
                {
                    response.Content.Headers.TryAddWithoutValidation(
                        header.Key, header.Value);
                }
                content.Dispose();
                return response;
            }
        }

        /// <summary>
        /// The two streams of one request, closed together.
        /// </summary>
        private sealed class Connection : IDisposable
        {
            public Stream Network;
            public SslStream Tls;

            public void Dispose()
            {
                Tls?.Dispose();
                Network?.Dispose();
            }
        }

        /// <summary>
        /// Reads the response from the TLS stream through a buffer, which
        /// holds any bytes read past the headers for the body.
        /// </summary>
        private sealed class Reader
        {
            private readonly Stream _stream;
            private readonly byte[] _buffer = new byte[8192];
            private int _start;
            private int _end;

            public Reader(Stream stream)
            {
                _stream = stream;
            }

            /// <summary>
            /// Read one line, ended by CRLF, of at most the bytes given.
            /// </summary>
            public async Task<string> ReadLineAsync(
                int limit,
                CancellationToken token)
            {
                var line = new StringBuilder();
                while (true)
                {
                    if (_start == _end && await FillAsync(token)
                        .ConfigureAwait(false) == false)
                    {
                        throw new HttpRequestException(
                            "The response ended within its headers.");
                    }
                    var b = _buffer[_start++];
                    if (b == (byte)'\n')
                    {
                        if (line.Length > 0 && line[line.Length - 1] == '\r')
                        {
                            line.Length--;
                        }
                        return line.ToString();
                    }
                    if (line.Length >= limit)
                    {
                        throw new HttpRequestException(
                            "The response's headers were longer than " +
                            MaxResponseHeaderBytes.ToString(
                                CultureInfo.InvariantCulture) +
                            " bytes.");
                    }
                    line.Append((char)b);
                }
            }

            /// <summary>
            /// Read up to count bytes, from the buffer first. Gives 0 at the
            /// end of the stream.
            /// </summary>
            public async Task<int> ReadAsync(
                byte[] destination,
                int offset,
                int count,
                CancellationToken token)
            {
                if (_start == _end && await FillAsync(token)
                    .ConfigureAwait(false) == false)
                {
                    return 0;
                }
                var taken = Math.Min(count, _end - _start);
                Array.Copy(_buffer, _start, destination, offset, taken);
                _start += taken;
                return taken;
            }

            private async Task<bool> FillAsync(CancellationToken token)
            {
                _start = 0;
                _end = await _stream.ReadAsync(_buffer, 0, _buffer.Length, token)
                    .ConfigureAwait(false);
                return _end > 0;
            }
        }

        /// <summary>
        /// The response body, read as it is asked for, of a fixed length,
        /// in chunks, or to the end of the connection. Disposing it closes
        /// the connection.
        /// </summary>
        private sealed class Body : Stream
        {
            private readonly Reader _reader;
            private readonly bool _chunked;
            private long _remaining;
            private bool _ended;

            public Connection Owner;
            public CancellationTokenRegistration Registration;

            private Body(Reader reader, bool chunked, long remaining)
            {
                _reader = reader;
                _chunked = chunked;
                _remaining = remaining;
                _ended = chunked == false && remaining == 0;
            }

            public static Body Fixed(Reader reader, long length) =>
                new Body(reader, false, length);

            public static Body Chunked(Reader reader) =>
                new Body(reader, true, 0);

            public static Body ToClose(Reader reader) =>
                new Body(reader, false, -1);

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count) =>
                ReadAsync(buffer, offset, count, CancellationToken.None)
                    .GetAwaiter().GetResult();

            public override async Task<int> ReadAsync(
                byte[] buffer,
                int offset,
                int count,
                CancellationToken cancellationToken)
            {
                if (_ended || count == 0)
                {
                    return 0;
                }
                // The token the request was sent with is no longer
                // watched once the headers are read, and a read on .NET
                // Framework checks its token only as it starts, so the
                // token of each read closes the connection for as long as
                // the read lasts.
                using (cancellationToken.Register(Owner.Dispose))
                {
                    try
                    {
                        return await ReadBodyAsync(
                                buffer, offset, count, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception) when (
                        cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }
                }
            }

            private async Task<int> ReadBodyAsync(
                byte[] buffer,
                int offset,
                int count,
                CancellationToken cancellationToken)
            {
                if (_chunked && _remaining == 0)
                {
                    _remaining = await NextChunkAsync(cancellationToken)
                        .ConfigureAwait(false);
                    if (_remaining == 0)
                    {
                        _ended = true;
                        return 0;
                    }
                }
                var wanted = _remaining < 0
                    ? count
                    : (int)Math.Min(count, _remaining);
                var read = await _reader.ReadAsync(
                        buffer, offset, wanted, cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    if (_remaining < 0)
                    {
                        _ended = true;
                        return 0;
                    }
                    throw new IOException("The response ended within its body.");
                }
                if (_remaining > 0)
                {
                    _remaining -= read;
                    if (_remaining == 0 && _chunked)
                    {
                        // The data of a chunk is followed by CRLF.
                        if ((await _reader.ReadLineAsync(
                                MaxChunkLineBytes, cancellationToken)
                            .ConfigureAwait(false)).Length != 0)
                        {
                            throw new IOException(
                                "A chunk of the response was not ended.");
                        }
                    }
                    else if (_remaining == 0)
                    {
                        _ended = true;
                    }
                }
                return read;
            }

            /// <summary>
            /// The size of the next chunk, reading past any trailer after
            /// the last.
            /// </summary>
            private async Task<long> NextChunkAsync(CancellationToken token)
            {
                var line = await _reader.ReadLineAsync(MaxChunkLineBytes, token)
                    .ConfigureAwait(false);
                var semicolon = line.IndexOf(';');
                var size = (semicolon >= 0 ? line.Substring(0, semicolon) : line)
                    .Trim();
                if (long.TryParse(size, NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture, out var chunk) == false ||
                    chunk < 0)
                {
                    throw new IOException(
                        "The size of a chunk of the response could not be read.");
                }
                if (chunk == 0)
                {
                    var trailer = MaxResponseHeaderBytes;
                    while (true)
                    {
                        var next = await _reader.ReadLineAsync(
                                Math.Min(trailer, MaxChunkLineBytes), token)
                            .ConfigureAwait(false);
                        trailer -= next.Length + 2;
                        if (next.Length == 0)
                        {
                            break;
                        }
                        if (trailer <= 0)
                        {
                            throw new IOException(
                                "The response's trailer was too long.");
                        }
                    }
                }
                return chunk;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) =>
                throw new NotSupportedException();

            public override void SetLength(long value) =>
                throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) =>
                throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Registration.Dispose();
                    Owner?.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
#endif
