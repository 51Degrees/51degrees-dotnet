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

namespace Examples.CustomFlowElement.Data
{
    //! [class]
    internal class StarSign
    {
        public StarSign(string name, DateTime start, DateTime end)
        {
            Name = name;
            Start = start.AddYears(-start.Year + 1);
            End = end.AddYears(-end.Year + 1);
        }

        public string Name { get; private set; }

        public DateTime Start { get; private set; }

        public DateTime End { get; private set; }

        /// <summary>
        /// Whether the month and day of a date are in the star sign, from
        /// its first day to its last. The year isn't used.
        /// </summary>
        /// <param name="date">The date of birth.</param>
        /// <returns>True if the date is in the star sign.</returns>
        public bool Contains(DateTime date)
        {
            var day = MonthAndDay(date);
            var first = MonthAndDay(Start);
            var last = MonthAndDay(End);
            // Capricorn runs over the end of the year, so its first day
            // comes after its last.
            return first <= last
                ? day >= first && day <= last
                : day >= first || day <= last;
        }

        private static int MonthAndDay(DateTime date) =>
            date.Month * 100 + date.Day;
    }
    //! [class]
}
