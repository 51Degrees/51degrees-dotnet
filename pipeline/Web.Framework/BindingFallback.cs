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
using System.Reflection;
using System.Security;
using System.Threading;

namespace FiftyOne.Pipeline.Web.Framework
{
    /// <summary>
    /// Loads the copy of an assembly in the application's folders when the
    /// version asked for is not there but a later version with the same
    /// name and public key is. The .NET Framework does that only for a
    /// version a binding redirect names, and a site built with
    /// PackageReference gets no binding redirects in its web.config, so
    /// without this a package built against an earlier version of a shared
    /// assembly, such as System.Memory, fails to load.
    /// </summary>
    internal static class BindingFallback
    {
        private static int _registered;

        [ThreadStatic]
        private static bool _resolving;

        /// <summary>
        /// Handles failed loads in the current application domain from now
        /// on. Calling it again does nothing.
        /// </summary>
        internal static void Register()
        {
            if (Interlocked.Exchange(ref _registered, 1) == 0)
            {
                AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            }
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            // Loading the later version can raise the event again, for the
            // same or another assembly, which is left to the loader.
            if (_resolving)
            {
                return null;
            }
            _resolving = true;
            try
            {
                return Find(new AssemblyName(args.Name));
            }
            catch (Exception ex) when (IsLoadFailure(ex))
            {
                // The loader then reports its own error, not this one.
                return null;
            }
            finally
            {
                _resolving = false;
            }
        }

        /// <summary>
        /// Loads a later version of the assembly from the application's
        /// folders, or returns null if there is none.
        /// </summary>
        private static Assembly Find(AssemblyName wanted)
        {
            var token = wanted.GetPublicKeyToken();
            if (wanted.Version == null || token == null || token.Length == 0)
            {
                return null;
            }
            foreach (var folder in Folders())
            {
                var path = Path.Combine(folder, wanted.Name + ".dll");
                if (File.Exists(path) == false)
                {
                    continue;
                }
                AssemblyName found;
                try
                {
                    found = AssemblyName.GetAssemblyName(path);
                }
                catch (Exception ex) when (IsLoadFailure(ex))
                {
                    continue;
                }
                // The same version has already failed to load, so only a
                // later one can help.
                if (found.Version <= wanted.Version ||
                    token.SequenceEqual(
                        found.GetPublicKeyToken() ?? new byte[0]) == false ||
                    string.Equals(
                        found.CultureName ?? "",
                        wanted.CultureName ?? "",
                        StringComparison.OrdinalIgnoreCase) == false)
                {
                    continue;
                }
                return Assembly.Load(found);
            }
            return null;
        }

        private static bool IsLoadFailure(Exception ex) =>
            ex is IOException ||
            ex is BadImageFormatException ||
            ex is UnauthorizedAccessException ||
            ex is SecurityException ||
            ex is ArgumentException;

        /// <summary>
        /// The folders the application loads its own assemblies from: the
        /// bin folder of a site, or the base folder of any other program.
        /// </summary>
        private static IEnumerable<string> Folders()
        {
            var domain = AppDomain.CurrentDomain;
            if (string.IsNullOrEmpty(domain.RelativeSearchPath) == false)
            {
                foreach (var path in domain.RelativeSearchPath.Split(
                    new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    yield return Path.Combine(domain.BaseDirectory, path);
                }
            }
            yield return domain.BaseDirectory;
        }
    }
}
