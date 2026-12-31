using System;
using System.Collections.Generic;
using System.Globalization;
using WhaleDiskWatch.Core;

namespace WhaleDiskWatch.Collectors
{
    internal static class StorageValues
    {
        private static readonly string[] Buses = {
            "Unknown", "SCSI", "ATAPI", "ATA", "IEEE 1394", "SSA", "Fibre Channel",
            "USB", "RAID", "iSCSI", "SAS", "SATA", "SD", "MMC", "Virtual",
            "File Backed Virtual", "Storage Spaces", "NVMe", "SCM", "UFS"
        };
        private static readonly string[] States = {
            "Unknown", "Other", "OK", "Degraded", "Stressed", "Predictive Failure",
            "Error", "Non-Recoverable Error", "Starting", "Stopping", "Stopped",
            "In Service", "No Contact", "Lost Communication", "Aborted", "Dormant",
            "Supporting Entity in Error", "Completed", "Power Mode", "Relocating"
        };

        internal static long? Bytes(object value)
        {
            long number;
            if (!long.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out number) || number < 0)
                throw new FormatException();
            return number;
        }

        internal static int? Code(object value)
        {
            long number = Bytes(value).Value;
            if (number > ushort.MaxValue)
                throw new FormatException();
            return (int)number;
        }

        internal static int? Counter(object value)
        {
            int code = Code(value).Value;
            if (code > byte.MaxValue)
                throw new FormatException();
            return code;
        }

        internal static HealthStatus? Health(object value)
        {
            switch (Code(value))
            {
                case 0: return HealthStatus.Normal;
                case 1: return HealthStatus.Attention;
                case 2: return HealthStatus.Warning;
                default: return HealthStatus.Unknown;
            }
        }

        private static string Lookup(int code, string[] names)
        {
            return code < names.Length ? names[code] : "Code " + code.ToString(CultureInfo.InvariantCulture);
        }

        internal static string Bus(object value)
        {
            return Lookup(Code(value).Value, Buses);
        }

        internal static string Media(object value)
        {
            int code = Code(value).Value;
            switch (code)
            {
                case 0: return "Unspecified";
                case 3: return "HDD";
                case 4: return "SSD";
                case 5: return "SCM";
                default: return "Code " + code.ToString(CultureInfo.InvariantCulture);
            }
        }

        internal static string Operations(object value)
        {
            Array codes = value as Array;
            if (codes == null)
                return Lookup(Code(value).Value, States);
            List<string> results = new List<string>();
            foreach (object entry in codes)
            {
                if (entry != null)
                    results.Add(Lookup(Code(entry).Value, States));
            }
            return results.Count == 0 ? null : string.Join(", ", results);
        }

        internal static bool? Readable(object value)
        {
            return !string.IsNullOrWhiteSpace(value as string);
        }

        internal static char? Letter(object value)
        {
            string text = value.ToString().Trim();
            if (text.Length == 0 || text == "\0")
                return null;
            char letter = char.ToUpperInvariant(text[0]);
            if (text.Length != 1 || letter < 'A' || letter > 'Z')
                throw new FormatException();
            return letter;
        }
    }
}
