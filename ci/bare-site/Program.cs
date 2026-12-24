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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web;
using System.Web.Hosting;

namespace FiftyOne.BareSite
{
    /// <summary>
    /// Runs in the site's application domain, which ASP.NET sets up from the
    /// site's Web.config and bin folder. Requests go through ASP.NET's classic
    /// pipeline, where the modules a package registers when ASP.NET starts it
    /// run as they would under IIS in classic mode. IIS's integrated pipeline
    /// and the system.webServer section are not used. Each assembly that fails
    /// to load is recorded, including any the site catches.
    /// </summary>
    public class Host : MarshalByRefObject
    {
        private readonly List<string> _loadFailures = new List<string>();

        public Host()
        {
            AppDomain.CurrentDomain.FirstChanceException += (sender, e) =>
            {
                if (e.Exception is FileLoadException == false &&
                    e.Exception is FileNotFoundException == false)
                {
                    return;
                }
                var message = e.Exception.Message;
                // Probes for satellite and serializer assemblies are expected
                // to fail. They are not faults.
                if (message.Contains(".resources") ||
                    message.Contains("XmlSerializers"))
                {
                    return;
                }
                lock (_loadFailures)
                {
                    if (_loadFailures.Contains(message) == false)
                    {
                        _loadFailures.Add(message);
                    }
                }
            };
        }

        /// <summary>
        /// Requests a page from the site and returns the status and the
        /// start of the body.
        /// </summary>
        public string Get(string page)
        {
            var output = new StringWriter();
            var request = new Request(page, output);
            HttpRuntime.ProcessRequest(request);
            if (request.Done.WaitOne(TimeSpan.FromMinutes(1)) == false)
            {
                return "status=timeout";
            }
            var body = output.ToString();
            return "status=" + request.Status + " start=" +
                body.Substring(0, Math.Min(200, body.Length))
                    .Replace("\r", " ").Replace("\n", " ");
        }

        public string[] LoadFailures()
        {
            lock (_loadFailures)
            {
                return _loadFailures.ToArray();
            }
        }

        public override object InitializeLifetimeService() => null;
    }

    /// <summary>
    /// A request with no body. Its status and end are recorded.
    /// </summary>
    public class Request : SimpleWorkerRequest
    {
        public int Status;

        public readonly ManualResetEvent Done = new ManualResetEvent(false);

        public Request(string page, TextWriter output)
            : base(page, "", output)
        {
        }

        public override void SendStatus(
            int statusCode,
            string statusDescription)
        {
            Status = statusCode;
            base.SendStatus(statusCode, statusDescription);
        }

        public override void EndOfRequest()
        {
            base.EndOfRequest();
            Done.Set();
        }
    }

    /// <summary>
    /// Hosts the site in the given folder, with this program in its bin
    /// folder. Prints a line for each page it requests and each
    /// assembly that failed to load.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var host = (Host)ApplicationHost.CreateApplicationHost(
                typeof(Host),
                "/",
                Path.GetFullPath(args[0]));
            foreach (var page in args.Skip(1))
            {
                Console.WriteLine("GET /" + page + " " + host.Get(page));
            }
            foreach (var failure in host.LoadFailures())
            {
                Console.WriteLine("load failure: " + failure);
            }
            return 0;
        }
    }
}
