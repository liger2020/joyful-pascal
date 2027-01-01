using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JoyfulPascal.Desktop.Core;

namespace JoyfulPascal.Desktop.AI
{
    public enum McpAccessScope
    {
        ReadOnly = 0,
        ReadWrite = 1
    }

    public sealed class McpToolDescriptor
    {
        public string ToolName { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public McpAccessScope Scope { get; }

        public McpToolDescriptor(string toolName, string displayName, string description, McpAccessScope scope)
        {
            ToolName = toolName ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            Description = description ?? string.Empty;
            Scope = scope;
        }
    }

    public sealed class IcsCalendarEvent
    {
        public string Summary { get; }
        public string Location { get; }
        public DateTime StartLocal { get; }
        public DateTime EndLocal { get; }
        public bool IsAllDay { get; }

        public IcsCalendarEvent(string summary, string location, DateTime startLocal, DateTime endLocal, bool isAllDay)
        {
            Summary = summary ?? string.Empty;
            Location = location ?? string.Empty;
            StartLocal = startLocal;
            EndLocal = endLocal;
            IsAllDay = isAllDay;
        }
    }

    /// <summary>
    /// Safe local RFC 5545 .ics calendar parser with 5 MB file limit and path traversal rejection.
    /// </summary>
    public static class LocalIcsCalendarAdapter
    {
        public const int MaxIcsBytes = 5 * 1024 * 1024;
        public const string ToolName = "calendar.list_upcoming";

        public static bool HasUnsafeColonOrAds(string rawPath)
        {
            if (string.IsNullOrEmpty(rawPath)) return false;
            for (int i = 0; i < rawPath.Length; i++)
            {
                if (rawPath[i] == ':')
                {
                    // Only a single Windows drive-letter prefix "X:\" or "X:/" at index 1 is permitted.
                    bool isValidDriveColon = i == 1 && char.IsLetter(rawPath[0]);
                    if (!isValidDriveColon)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public static bool TryValidateIcsPath(string rawPath, out string canonicalPath, out string error)
        {
            canonicalPath = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(rawPath))
            {
                error = "Calendar .ics path is not configured.";
                return false;
            }

            string trimmed = rawPath.Trim();
            if (trimmed.Contains("..", StringComparison.Ordinal))
            {
                error = "Path traversal ('..') is blocked.";
                return false;
            }

            if (HasUnsafeColonOrAds(trimmed))
            {
                error = "NTFS alternate data streams (':') are blocked for calendar .ics paths.";
                return false;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                error = "UNC and Windows device paths are blocked for calendar .ics files.";
                return false;
            }

            try
            {
                canonicalPath = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                error = $"Invalid .ics path: {ex.Message}";
                return false;
            }

            if (!string.Equals(Path.GetExtension(canonicalPath), ".ics", StringComparison.OrdinalIgnoreCase))
            {
                error = "Calendar file must have a .ics extension.";
                return false;
            }

            if (!File.Exists(canonicalPath))
            {
                error = "Calendar .ics file does not exist.";
                return false;
            }

            if (ManagedPdfTextExtractor.HasReparsePointInPath(canonicalPath))
            {
                error = "Symbolic links and junctions are blocked for calendar .ics files.";
                return false;
            }

            var info = new FileInfo(canonicalPath);
            if (info.Length > MaxIcsBytes)
            {
                error = $"Calendar .ics file exceeds {MaxIcsBytes} bytes safety limit.";
                return false;
            }

            return true;
        }

        public static string UnfoldRfc5545Lines(string rawIcs)
        {
            if (string.IsNullOrEmpty(rawIcs)) return string.Empty;
            string normalized = rawIcs.Replace("\r\n", "\n");
            var sb = new StringBuilder(normalized.Length);
            string[] lines = normalized.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (i > 0 && line.Length > 0 && (line[0] == ' ' || line[0] == '\t'))
                {
                    sb.Append(line.Substring(1));
                }
                else
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(line);
                }
            }
            return sb.ToString();
        }

        public static List<IcsCalendarEvent> ParseEvents(string rawIcs, DateTime nowLocal, int daysAhead = 7)
        {
            var results = new List<IcsCalendarEvent>();
            if (string.IsNullOrWhiteSpace(rawIcs)) return results;

            int safeDays = Math.Clamp(daysAhead, 1, 30);
            DateTime windowStart = nowLocal.Date;
            DateTime windowEnd = nowLocal.Date.AddDays(safeDays + 1);

            string unfolded = UnfoldRfc5545Lines(rawIcs);
            string[] lines = unfolded.Split('\n');

            bool inEvent = false;
            string summary = string.Empty;
            string location = string.Empty;
            DateTime? dtStart = null;
            DateTime? dtEnd = null;
            bool isAllDay = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (string.Equals(line.Trim(), "BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    inEvent = true;
                    summary = string.Empty;
                    location = string.Empty;
                    dtStart = null;
                    dtEnd = null;
                    isAllDay = false;
                    continue;
                }

                if (string.Equals(line.Trim(), "END:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (inEvent && dtStart.HasValue)
                    {
                        DateTime endVal = dtEnd ?? dtStart.Value.AddHours(1);
                        if (endVal >= windowStart && dtStart.Value <= windowEnd)
                        {
                            results.Add(new IcsCalendarEvent(
                                string.IsNullOrWhiteSpace(summary) ? "(Untitled event)" : summary,
                                location,
                                dtStart.Value,
                                endVal,
                                isAllDay));
                        }
                    }
                    inEvent = false;
                    continue;
                }

                if (!inEvent) continue;
                int colonIdx = line.IndexOf(':');
                if (colonIdx <= 0) continue;

                string propPart = line.Substring(0, colonIdx);
                string valuePart = line.Substring(colonIdx + 1);
                string propName = propPart.Split(';')[0].Trim().ToUpperInvariant();

                switch (propName)
                {
                    case "SUMMARY":
                        summary = UnescapeIcsText(valuePart);
                        break;
                    case "LOCATION":
                        location = UnescapeIcsText(valuePart);
                        break;
                    case "DTSTART":
                        if (TryParseIcsDateTime(propPart, valuePart, out DateTime parsedStart, out bool allDay))
                        {
                            dtStart = parsedStart;
                            isAllDay = allDay;
                        }
                        break;
                    case "DTEND":
                        if (TryParseIcsDateTime(propPart, valuePart, out DateTime parsedEnd, out _))
                        {
                            dtEnd = parsedEnd;
                        }
                        break;
                }
            }

            results.Sort((a, b) => a.StartLocal.CompareTo(b.StartLocal));
            return results;
        }

        public static bool TryListUpcoming(
            string rawPath,
            DateTime nowLocal,
            int daysAhead,
            out List<IcsCalendarEvent> events,
            out string summary,
            out string error)
        {
            events = new List<IcsCalendarEvent>();
            summary = string.Empty;
            if (!TryValidateIcsPath(rawPath, out string canonical, out error))
            {
                return false;
            }

            string raw = File.ReadAllText(canonical, Encoding.UTF8);
            events = ParseEvents(raw, nowLocal, daysAhead);
            if (events.Count == 0)
            {
                summary = $"No upcoming calendar events in the next {Math.Clamp(daysAhead, 1, 30)} day(s).";
            }
            else
            {
                var sb = new StringBuilder();
                sb.Append(events.Count).Append(" upcoming event(s):");
                int show = Math.Min(5, events.Count);
                for (int i = 0; i < show; i++)
                {
                    IcsCalendarEvent e = events[i];
                    string timeStr = e.IsAllDay
                        ? e.StartLocal.ToString("MMM d (All day)", CultureInfo.InvariantCulture)
                        : e.StartLocal.ToString("MMM d HH:mm", CultureInfo.InvariantCulture);
                    sb.Append(" ").Append(timeStr).Append(" ").Append(e.Summary);
                    if (!string.IsNullOrWhiteSpace(e.Location))
                    {
                        sb.Append(" @ ").Append(e.Location);
                    }
                    if (i < show - 1) sb.Append(";");
                }
                summary = sb.ToString();
            }
            return true;
        }

        public static bool TryAppendEvent(
            string rawPath,
            string title,
            DateTime startLocal,
            int durationMinutes,
            string location,
            DateTime nowUtc,
            out string summary,
            out string error)
        {
            summary = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(rawPath))
            {
                error = "Calendar .ics path is not configured.";
                return false;
            }

            string trimmed = rawPath.Trim();
            if (trimmed.Contains("..", StringComparison.Ordinal))
            {
                error = "Path traversal ('..') is blocked.";
                return false;
            }

            if (HasUnsafeColonOrAds(trimmed))
            {
                error = "Alternate data streams or unsafe colon paths are blocked for calendar .ics files.";
                return false;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                error = "UNC and Windows device paths are blocked for calendar .ics files.";
                return false;
            }

            string canonical;
            try
            {
                canonical = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                error = $"Invalid .ics path: {ex.Message}";
                return false;
            }

            if (!string.Equals(Path.GetExtension(canonical), ".ics", StringComparison.OrdinalIgnoreCase))
            {
                error = "Calendar file must have a .ics extension.";
                return false;
            }

            string cleanTitle = PersonalAssistantActionParser.SanitizeSingleLine(title, PersonalAssistantActionParser.MaxTitleLength);
            if (cleanTitle.Length == 0)
            {
                error = "Calendar event title cannot be empty.";
                return false;
            }

            string parentDir = Path.GetDirectoryName(canonical);
            if (string.IsNullOrWhiteSpace(parentDir))
            {
                error = "Invalid calendar parent directory.";
                return false;
            }

            if (ManagedPdfTextExtractor.HasReparsePointInPath(parentDir))
            {
                error = "Symbolic links and junctions are blocked for calendar .ics files.";
                return false;
            }

            if (!Directory.Exists(parentDir))
            {
                try
                {
                    Directory.CreateDirectory(parentDir);
                }
                catch (Exception ex)
                {
                    error = $"Could not create calendar directory: {ex.Message}";
                    return false;
                }
            }

            if (File.Exists(canonical))
            {
                if (ManagedPdfTextExtractor.HasReparsePointInPath(canonical))
                {
                    error = "Symbolic links and junctions are blocked for calendar .ics files.";
                    return false;
                }
                var info = new FileInfo(canonical);
                if (info.Length > MaxIcsBytes)
                {
                    error = $"Calendar .ics file exceeds {MaxIcsBytes} bytes safety limit.";
                    return false;
                }
            }

            int safeDuration = Math.Clamp(
                durationMinutes,
                PersonalAssistantActionParser.MinEventDurationMinutes,
                PersonalAssistantActionParser.MaxEventDurationMinutes);
            DateTime endLocal = startLocal.AddMinutes(safeDuration);
            string cleanLoc = PersonalAssistantActionParser.SanitizeSingleLine(location, PersonalAssistantActionParser.MaxLocationLength);

            var vevent = new StringBuilder(256);
            vevent.Append("BEGIN:VEVENT\r\n");
            vevent.Append("UID:").Append(Guid.NewGuid().ToString("N")).Append("@miyuki.local\r\n");
            vevent.Append("DTSTAMP:").Append(nowUtc.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            vevent.Append("DTSTART:").Append(startLocal.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)).Append("\r\n");
            vevent.Append("DTEND:").Append(endLocal.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)).Append("\r\n");
            vevent.Append("SUMMARY:").Append(EscapeIcsText(cleanTitle)).Append("\r\n");
            if (cleanLoc.Length > 0)
            {
                vevent.Append("LOCATION:").Append(EscapeIcsText(cleanLoc)).Append("\r\n");
            }
            vevent.Append("END:VEVENT\r\n");

            string updatedContent;
            if (File.Exists(canonical))
            {
                string existing = File.ReadAllText(canonical, Encoding.UTF8);
                int endCalIdx = existing.LastIndexOf("END:VCALENDAR", StringComparison.OrdinalIgnoreCase);
                if (endCalIdx >= 0)
                {
                    string prefix = existing.Substring(0, endCalIdx);
                    if (prefix.Length > 0 && !prefix.EndsWith("\n", StringComparison.Ordinal))
                    {
                        prefix += "\r\n";
                    }
                    updatedContent = prefix + vevent + existing.Substring(endCalIdx);
                }
                else
                {
                    updatedContent = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//JoyfulPascal//Miyuki Companion//EN\r\n" + vevent + "END:VCALENDAR\r\n";
                }
            }
            else
            {
                updatedContent = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//JoyfulPascal//Miyuki Companion//EN\r\n" + vevent + "END:VCALENDAR\r\n";
            }

            byte[] outBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(updatedContent);
            if (outBytes.Length > MaxIcsBytes)
            {
                error = $"Calendar .ics write would exceed {MaxIcsBytes} bytes safety limit.";
                return false;
            }

            try
            {
                AtomicFileHelper.WriteAllBytesAtomic(canonical, outBytes, writeThrough: false);
            }
            catch (Exception ex)
            {
                error = $"Failed writing calendar .ics file: {ex.Message}";
                return false;
            }

            string locNote = cleanLoc.Length > 0 ? $" @ {cleanLoc}" : string.Empty;
            summary = $"Added calendar event \"{cleanTitle}\" ({startLocal.ToString("MMM d HH:mm", CultureInfo.InvariantCulture)}, {safeDuration}m{locNote}) to {Path.GetFileName(canonical)}.";
            return true;
        }

        private static string EscapeIcsText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            return raw
                .Replace("\\", "\\\\")
                .Replace(";", "\\;")
                .Replace(",", "\\,")
                .Replace("\r\n", "\\n")
                .Replace("\n", "\\n");
        }

        private static bool TryParseIcsDateTime(string propPart, string rawVal, out DateTime localDt, out bool isAllDay)
        {
            localDt = default;
            isAllDay = false;
            if (string.IsNullOrWhiteSpace(rawVal)) return false;

            string val = rawVal.Trim();
            if (propPart.IndexOf("VALUE=DATE", StringComparison.OrdinalIgnoreCase) >= 0 || val.Length == 8)
            {
                if (DateTime.TryParseExact(val, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dateOnly))
                {
                    localDt = dateOnly;
                    isAllDay = true;
                    return true;
                }
            }

            if (val.EndsWith("Z", StringComparison.OrdinalIgnoreCase))
            {
                if (DateTime.TryParseExact(val, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime utcDt))
                {
                    localDt = utcDt.ToLocalTime();
                    return true;
                }
            }

            if (DateTime.TryParseExact(val, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime localParsed))
            {
                localDt = localParsed;
                return true;
            }

            return false;
        }

        private static string UnescapeIcsText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            return raw
                .Replace("\\n", " ")
                .Replace("\\N", " ")
                .Replace("\\,", ",")
                .Replace("\\;", ";")
                .Replace("\\\\", "\\")
                .Trim();
        }
    }

    /// <summary>
    /// Safe read-only local git status/diff-stat & build log summary adapter with 5s process timeout.
    /// </summary>
    public static class LocalGitAndBuildLogAdapter
    {
        public const string ToolName = "workspace.summarize_git_and_logs";
        public const int ProcessTimeoutMs = 5000;
        public const int MaxLogFileBytes = 512 * 1024;
        public const int MaxGitConfigBytes = 512 * 1024;

        public delegate (bool Ok, string StdOut, string StdErr) ProcessRunner(
            string workingDir,
            string executable,
            IReadOnlyList<string> args,
            int timeoutMs);

        public static bool TryValidateRepoDirectory(string rawDir, out string canonicalDir, out string error)
        {
            canonicalDir = string.Empty;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(rawDir))
            {
                error = "Git/workspace directory is not configured.";
                return false;
            }

            string trimmed = rawDir.Trim();
            if (trimmed.Contains("..", StringComparison.Ordinal))
            {
                error = "Path traversal ('..') is blocked.";
                return false;
            }

            if (LocalIcsCalendarAdapter.HasUnsafeColonOrAds(trimmed))
            {
                error = "NTFS alternate data streams (':') are blocked for workspace directories.";
                return false;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                error = "UNC and Windows device paths are blocked for workspace directories.";
                return false;
            }

            try
            {
                canonicalDir = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                error = $"Invalid directory path: {ex.Message}";
                return false;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(canonicalDir))
            {
                error = "Symbolic links and NTFS junctions are blocked for workspace directories.";
                return false;
            }

            if (!Directory.Exists(canonicalDir))
            {
                error = "Workspace directory does not exist.";
                return false;
            }

            return true;
        }

        private static readonly string[] SafeGitBaseFlags =
        {
            "-c", "core.fsmonitor=false",
            "-c", "core.hooksPath=NUL",
            "-c", "core.attributesFile=NUL",
            "-c", "diff.external=",
            "-c", "core.pager=cat",
            "-c", "submodule.recurse=false",
            "--no-optional-locks"
        };

        private const int MaxSubmoduleScanDepth = 12;
        private const int MaxSubmoduleDirsScanned = 256;
        private const int MaxSubmoduleConfigsValidated = 128;

        private static readonly HashSet<string> GitInternalSubdirsToSkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "objects",
            "refs",
            "logs",
            "hooks",
            "info",
            "branches",
            "rr-cache"
        };

        /// <summary>
        /// Inspects any discovered repository .git/config (including all ancestor directories,
        /// .git gitdir pointer files, linked worktree commondir, and config.worktree) and
        /// rejects executable filter/textconv/command/include keys before launching git.exe.
        /// </summary>
        public static bool TryValidateGitConfigSafety(string repoDir, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(repoDir)) return true;

            try
            {
                var dir = new DirectoryInfo(Path.GetFullPath(repoDir));
                while (dir != null)
                {
                    if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        error = "Repository ancestor directory is a symbolic link or junction.";
                        return false;
                    }

                    string dotGit = Path.Combine(dir.FullName, ".git");
                    string gitDirPath = null;
                    if (Directory.Exists(dotGit))
                    {
                        if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(dotGit))
                        {
                            error = "Repository .git directory cannot be a symbolic link or junction.";
                            return false;
                        }
                        gitDirPath = dotGit;
                    }
                    else if (File.Exists(dotGit))
                    {
                        if (!TryReadSmallGitPointerFile(dotGit, 4096, out string ptrText, out error))
                        {
                            return false;
                        }
                        string trimmedPtr = ptrText.Trim();
                        if (!trimmedPtr.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
                        {
                            error = "Malformed .git pointer file.";
                            return false;
                        }
                        string rawTarget = trimmedPtr.Substring("gitdir:".Length).Trim();
                        if (string.IsNullOrWhiteSpace(rawTarget) ||
                            LocalIcsCalendarAdapter.HasUnsafeColonOrAds(rawTarget) ||
                            JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(rawTarget))
                        {
                            error = "Unsafe gitdir target in .git pointer file.";
                            return false;
                        }
                        string resolvedTarget = Path.IsPathRooted(rawTarget)
                            ? Path.GetFullPath(rawTarget)
                            : Path.GetFullPath(Path.Combine(dir.FullName, rawTarget));
                        if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(resolvedTarget))
                        {
                            error = "Resolved gitdir target contains a symbolic link or junction.";
                            return false;
                        }
                        gitDirPath = resolvedTarget;
                    }

                    if (gitDirPath != null)
                    {
                        return TryValidateGitDirConfigs(gitDirPath, out error);
                    }

                    dir = dir.Parent;
                }
            }
            catch (Exception ex)
            {
                error = $"Failed inspecting .git/config safety: {ex.Message}";
                return false;
            }

            return true;
        }

        private static bool TryValidateGitDirConfigs(string gitDirPath, out string error)
        {
            error = string.Empty;
            if (!TryValidateSingleGitConfigFile(Path.Combine(gitDirPath, "config"), out error))
            {
                return false;
            }
            if (!TryValidateSingleGitConfigFile(Path.Combine(gitDirPath, "config.worktree"), out error))
            {
                return false;
            }
            if (!TryValidateSubmoduleGitConfigs(gitDirPath, out error))
            {
                return false;
            }

            string commonDirFile = Path.Combine(gitDirPath, "commondir");
            if (File.Exists(commonDirFile))
            {
                if (!TryValidateLinkedCommonDirConfigs(gitDirPath, commonDirFile, validateSubmodules: true, out error))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryValidateLinkedCommonDirConfigs(
            string gitDirPath,
            string commonDirFile,
            bool validateSubmodules,
            out string error)
        {
            error = string.Empty;
            if (!TryReadSmallGitPointerFile(commonDirFile, 4096, out string rawCommon, out error))
            {
                return false;
            }
            string trimmedCommon = rawCommon.Trim();
            if (string.IsNullOrWhiteSpace(trimmedCommon) ||
                LocalIcsCalendarAdapter.HasUnsafeColonOrAds(trimmedCommon) ||
                JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(trimmedCommon))
            {
                error = "Unsafe commondir pointer in linked git worktree.";
                return false;
            }
            string commonDirPath = Path.IsPathRooted(trimmedCommon)
                ? Path.GetFullPath(trimmedCommon)
                : Path.GetFullPath(Path.Combine(gitDirPath, trimmedCommon));
            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(commonDirPath))
            {
                error = "Resolved git commondir contains a symbolic link or junction.";
                return false;
            }
            if (!TryValidateSingleGitConfigFile(Path.Combine(commonDirPath, "config"), out error))
            {
                return false;
            }
            if (!TryValidateSingleGitConfigFile(Path.Combine(commonDirPath, "config.worktree"), out error))
            {
                return false;
            }
            if (validateSubmodules && !TryValidateSubmoduleGitConfigs(commonDirPath, out error))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// SEC-02: Bounded recursive inspection of .git/modules/**/config (and config.worktree),
        /// rejecting reparse points and any dangerous executable/include directives using the
        /// exact same validator as root .git/config.
        /// </summary>
        private static bool TryValidateSubmoduleGitConfigs(string gitDirPath, out string error)
        {
            error = string.Empty;
            string modulesDir = Path.Combine(gitDirPath, "modules");
            if (!Directory.Exists(modulesDir))
            {
                if (File.Exists(modulesDir) && JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(modulesDir))
                {
                    error = "Repository .git/modules cannot be a symbolic link or junction.";
                    return false;
                }
                return true;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(modulesDir))
            {
                error = "Repository .git/modules cannot be a symbolic link or junction.";
                return false;
            }

            var stack = new Stack<(DirectoryInfo Dir, int Depth)>();
            stack.Push((new DirectoryInfo(modulesDir), 0));
            int dirsScanned = 0;
            int configsValidated = 0;

            while (stack.Count > 0)
            {
                (DirectoryInfo currentDir, int depth) = stack.Pop();
                if ((currentDir.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    error = $"Submodule git directory '{currentDir.Name}' cannot be a symbolic link or junction.";
                    return false;
                }

                dirsScanned++;
                if (dirsScanned > MaxSubmoduleDirsScanned)
                {
                    error = $"Repository .git/modules exceeded safe directory scan limit ({MaxSubmoduleDirsScanned}).";
                    return false;
                }

                string cfgPath = Path.Combine(currentDir.FullName, "config");
                string wtCfgPath = Path.Combine(currentDir.FullName, "config.worktree");
                string headPath = Path.Combine(currentDir.FullName, "HEAD");
                string commonDirPath = Path.Combine(currentDir.FullName, "commondir");

                if (Directory.Exists(cfgPath) || Directory.Exists(wtCfgPath))
                {
                    error = $"Unexpected directory named 'config' inside submodule gitdir '{currentDir.Name}'.";
                    return false;
                }

                bool hasConfig = File.Exists(cfgPath);
                bool hasWtConfig = File.Exists(wtCfgPath);
                bool isModulesContainer = depth == 0 || string.Equals(currentDir.Name, "modules", StringComparison.OrdinalIgnoreCase);
                bool isGitDir = !isModulesContainer && (hasConfig || File.Exists(headPath));

                if (hasConfig)
                {
                    configsValidated++;
                    if (configsValidated > MaxSubmoduleConfigsValidated)
                    {
                        error = $"Repository .git/modules exceeded safe config limit ({MaxSubmoduleConfigsValidated}).";
                        return false;
                    }
                    if (!TryValidateSingleGitConfigFile(cfgPath, out error))
                    {
                        return false;
                    }
                }

                if (hasWtConfig)
                {
                    configsValidated++;
                    if (configsValidated > MaxSubmoduleConfigsValidated)
                    {
                        error = $"Repository .git/modules exceeded safe config limit ({MaxSubmoduleConfigsValidated}).";
                        return false;
                    }
                    if (!TryValidateSingleGitConfigFile(wtCfgPath, out error))
                    {
                        return false;
                    }
                }

                if (File.Exists(commonDirPath))
                {
                    if (!TryValidateLinkedCommonDirConfigs(currentDir.FullName, commonDirPath, validateSubmodules: false, out error))
                    {
                        return false;
                    }
                }

                foreach (DirectoryInfo child in currentDir.EnumerateDirectories())
                {
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        error = $"Submodule git directory '{child.Name}' cannot be a symbolic link or junction.";
                        return false;
                    }
                    if (isGitDir && GitInternalSubdirsToSkip.Contains(child.Name) && !LooksLikeNestedSubmoduleOrGitDir(child.FullName))
                    {
                        continue;
                    }
                    if (depth + 1 > MaxSubmoduleScanDepth)
                    {
                        error = $"Repository .git/modules nesting exceeded safe depth limit ({MaxSubmoduleScanDepth}).";
                        return false;
                    }
                    stack.Push((child, depth + 1));
                }
            }

            return true;
        }

        private static bool LooksLikeNestedSubmoduleOrGitDir(string dirPath)
        {
            return File.Exists(Path.Combine(dirPath, "config")) ||
                   File.Exists(Path.Combine(dirPath, "config.worktree")) ||
                   File.Exists(Path.Combine(dirPath, "HEAD")) ||
                   Directory.Exists(Path.Combine(dirPath, "modules"));
        }

        private static bool TryReadSmallGitPointerFile(string path, int maxBytes, out string text, out string error)
        {
            text = string.Empty;
            error = string.Empty;
            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(path))
            {
                error = $"Git metadata file '{Path.GetFileName(path)}' cannot be a symbolic link or junction.";
                return false;
            }
            if (!TryReadBoundedText(path, maxBytes, out text))
            {
                error = $"Git metadata file '{Path.GetFileName(path)}' exceeds {maxBytes} byte safety limit.";
                return false;
            }
            return true;
        }

        private static bool TryValidateSingleGitConfigFile(string configPath, out string error)
        {
            error = string.Empty;
            if (!File.Exists(configPath)) return true;
            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(configPath))
            {
                error = $"Repository git config '{Path.GetFileName(configPath)}' cannot be a symbolic link or junction.";
                return false;
            }
            if (!TryReadBoundedText(configPath, MaxGitConfigBytes, out string cfgText))
            {
                error = $"Repository git config '{Path.GetFileName(configPath)}' exceeds {MaxGitConfigBytes} byte safety limit.";
                return false;
            }
            return ValidateGitConfigText(cfgText, out error);
        }

        private static bool TryReadBoundedText(string filePath, int maxBytes, out string text)
        {
            text = string.Empty;
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var ms = new MemoryStream();
            byte[] buf = new byte[4096];
            int total = 0;
            while (true)
            {
                int toRead = Math.Min(buf.Length, (maxBytes + 1) - total);
                int read = fs.Read(buf, 0, toRead);
                if (read <= 0) break;
                total += read;
                if (total > maxBytes) return false;
                ms.Write(buf, 0, read);
            }
            byte[] raw = ms.ToArray();
            int start = (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
            text = Encoding.UTF8.GetString(raw, start, raw.Length - start);
            return true;
        }

        private static List<string> UnfoldGitConfigLines(string configText)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(configText)) return result;

            configText = configText.TrimStart('\uFEFF');
            string[] rawLines = configText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var acc = new StringBuilder();
            for (int i = 0; i < rawLines.Length; i++)
            {
                string raw = rawLines[i];
                if (acc.Length == 0)
                {
                    string leadingTrim = raw.TrimStart();
                    if (leadingTrim.Length == 0 || leadingTrim[0] == '#' || leadingTrim[0] == ';')
                    {
                        continue;
                    }
                }

                int trailingSlashes = 0;
                for (int k = raw.Length - 1; k >= 0 && raw[k] == '\\'; k--)
                {
                    trailingSlashes++;
                }

                if ((trailingSlashes & 1) == 1)
                {
                    acc.Append(raw, 0, raw.Length - 1);
                }
                else
                {
                    acc.Append(raw);
                    result.Add(acc.ToString());
                    acc.Clear();
                }
            }
            if (acc.Length > 0)
            {
                result.Add(acc.ToString());
            }
            return result;
        }

        private static int FindClosingBracketOutsideQuotes(string text, int openBracketIndex)
        {
            bool inQuotes = false;
            bool escaped = false;
            for (int i = openBracketIndex + 1; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (c == '\\')
                    {
                        escaped = true;
                    }
                    else if (c == '"')
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inQuotes = true;
                    }
                    else if (c == ']')
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        public static bool ValidateGitConfigText(string configText, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrEmpty(configText)) return true;

            string currentSection = string.Empty;
            List<string> lines = UnfoldGitConfigLines(configText);
            for (int i = 0; i < lines.Count; i++)
            {
                string remaining = lines[i].Trim();
                if (remaining.Length == 0 || remaining[0] == '#' || remaining[0] == ';') continue;

                // Parse one or more leading [section] headers AND continue parsing any trailing key = val on the same line.
                while (remaining.Length > 0 && remaining[0] == '[')
                {
                    int closeIdx = FindClosingBracketOutsideQuotes(remaining, 0);
                    if (closeIdx < 0)
                    {
                        error = "Malformed unclosed section header in .git/config.";
                        return false;
                    }
                    string header = remaining.Substring(1, closeIdx - 1).Trim();
                    int spIdx = header.IndexOfAny(new[] { '.', ' ', '\t', '"' });
                    currentSection = (spIdx >= 0 ? header.Substring(0, spIdx) : header).Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(currentSection))
                    {
                        error = "Malformed empty section header in .git/config.";
                        return false;
                    }
                    if (currentSection == "include" || currentSection == "includeif")
                    {
                        error = $"Blocked untrusted .git/config section '[{header}]' (external config include forbidden).";
                        return false;
                    }
                    remaining = remaining.Substring(closeIdx + 1).TrimStart();
                }

                if (remaining.Length == 0 || remaining[0] == '#' || remaining[0] == ';') continue;

                int eqIdx = remaining.IndexOf('=');
                string key = (eqIdx >= 0 ? remaining.Substring(0, eqIdx) : remaining).Trim().ToLowerInvariant();
                string val = eqIdx >= 0 ? remaining.Substring(eqIdx + 1).Trim() : string.Empty;
                int commentIdx = val.IndexOfAny(new[] { '#', ';' });
                if (commentIdx >= 0 && !val.StartsWith("\"", StringComparison.Ordinal))
                {
                    val = val.Substring(0, commentIdx).Trim();
                }
                string unquotedVal = val.Trim('"', '\'').Trim();

                if (currentSection == "filter" && (key == "clean" || key == "smudge" || key == "process"))
                {
                    error = $"Blocked executable .git/config filter key '{currentSection}.{key}'.";
                    return false;
                }
                if (currentSection == "diff" && (key == "textconv" || key == "command" || key == "external"))
                {
                    error = $"Blocked executable .git/config diff key '{currentSection}.{key}'.";
                    return false;
                }
                if ((currentSection == "merge" || currentSection == "mergetool" || currentSection == "difftool") &&
                    (key == "driver" || key == "cmd" || key == "command"))
                {
                    error = $"Blocked executable .git/config key '{currentSection}.{key}'.";
                    return false;
                }
                if (currentSection == "core")
                {
                    if ((key == "fsmonitor" && !string.Equals(unquotedVal, "false", StringComparison.OrdinalIgnoreCase) && !string.Equals(unquotedVal, "0", StringComparison.OrdinalIgnoreCase)) ||
                        (key == "hookspath" && !string.Equals(unquotedVal, "nul", StringComparison.OrdinalIgnoreCase) && !string.Equals(unquotedVal, "/dev/null", StringComparison.OrdinalIgnoreCase)) ||
                        key == "sshcommand" || key == "askpass" || key == "pager" || key == "editor" ||
                        key == "attributesfile" || key == "gitproxy" || key == "alternaterefscommand")
                    {
                        error = $"Blocked executable/override .git/config key 'core.{key}'.";
                        return false;
                    }
                }
                if (currentSection == "credential" && key == "helper")
                {
                    error = "Blocked executable .git/config key 'credential.helper'.";
                    return false;
                }
                if (key == "command" || key == "textconv" || key == "clean" || key == "smudge" ||
                    key == "process" || key == "driver" || key == "external" ||
                    key == "sshcommand" || key == "gitproxy" || key == "alternaterefscommand")
                {
                    error = $"Blocked executable .git/config key '{currentSection}.{key}'.";
                    return false;
                }
                if (currentSection == "alias" && unquotedVal.StartsWith("!", StringComparison.Ordinal))
                {
                    error = $"Blocked shell-executing .git/config alias '{key}'.";
                    return false;
                }
            }

            return true;
        }

        public static string[] BuildSafeGitArgs(params string[] subcommandArgs)
        {
            int subLen = subcommandArgs != null ? subcommandArgs.Length : 0;
            var result = new string[SafeGitBaseFlags.Length + subLen];
            Array.Copy(SafeGitBaseFlags, 0, result, 0, SafeGitBaseFlags.Length);
            if (subLen > 0)
            {
                Array.Copy(subcommandArgs, 0, result, SafeGitBaseFlags.Length, subLen);
            }
            return result;
        }

        public static string ResolveTrustedGitExecutablePath(string workingDir)
        {
            string normalizedWorkDir = string.Empty;
            if (!string.IsNullOrWhiteSpace(workingDir))
            {
                try
                {
                    normalizedWorkDir = Path.GetFullPath(workingDir)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;
                }
                catch (Exception)
                {
                    normalizedWorkDir = string.Empty;
                }
            }

            var candidates = new List<string>(8);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(pf))
            {
                candidates.Add(Path.Combine(pf, "Git", "cmd", "git.exe"));
                candidates.Add(Path.Combine(pf, "Git", "bin", "git.exe"));
            }
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf86))
            {
                candidates.Add(Path.Combine(pf86, "Git", "cmd", "git.exe"));
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            string[] pathDirs = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < pathDirs.Length; i++)
            {
                string rawEntry = pathDirs[i].Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(rawEntry) || rawEntry == "." || !Path.IsPathRooted(rawEntry))
                {
                    continue;
                }
                if (rawEntry.StartsWith(@"\\", StringComparison.Ordinal) || rawEntry.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }
                candidates.Add(Path.Combine(rawEntry, "git.exe"));
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                string cand = candidates[i];
                try
                {
                    string full = Path.GetFullPath(cand);
                    if (!string.IsNullOrEmpty(normalizedWorkDir) &&
                        full.StartsWith(normalizedWorkDir, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (File.Exists(full) && !ManagedPdfTextExtractor.HasReparsePointInPath(full))
                    {
                        return full;
                    }
                }
                catch (Exception)
                {
                    // Skip malformed PATH candidate
                }
            }

            return string.Empty;
        }

        public static bool TrySummarizeWorkspace(
            string rawDir,
            out string summary,
            out string error,
            ProcessRunner runnerOverride = null)
        {
            summary = string.Empty;
            if (!TryValidateRepoDirectory(rawDir, out string canonicalDir, out error))
            {
                return false;
            }

            if (!TryValidateGitConfigSafety(canonicalDir, out error))
            {
                return false;
            }

            string gitExe = ResolveTrustedGitExecutablePath(canonicalDir);
            ProcessRunner runner = runnerOverride ?? RunProcessSafe;
            bool stOk = false;
            string statusOut = string.Empty;
            string statusErr = string.Empty;
            bool dfOk = false;
            string diffOut = string.Empty;

            if (!string.IsNullOrEmpty(gitExe) || runnerOverride != null)
            {
                string execPath = !string.IsNullOrEmpty(gitExe) ? gitExe : "git";
                string[] statusArgs = BuildSafeGitArgs("status", "--short", "--ignore-submodules=all");
                string[] diffArgs = BuildSafeGitArgs("diff", "--no-ext-diff", "--no-textconv", "--ignore-submodules=all", "--stat");
                (stOk, statusOut, statusErr) = runner(canonicalDir, execPath, statusArgs, ProcessTimeoutMs);
                (dfOk, diffOut, _) = runner(canonicalDir, execPath, diffArgs, ProcessTimeoutMs);
            }
            else
            {
                statusErr = "trusted git executable not found";
            }

            var sb = new StringBuilder();
            if (stOk)
            {
                string[] changedLines = string.IsNullOrWhiteSpace(statusOut)
                    ? Array.Empty<string>()
                    : statusOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                sb.Append($"Git status: {changedLines.Length} modified/untracked file(s)");
                if (dfOk && !string.IsNullOrWhiteSpace(diffOut))
                {
                    string[] diffLines = diffOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (diffLines.Length > 0)
                    {
                        sb.Append(" (").Append(diffLines[diffLines.Length - 1].Trim()).Append(')');
                    }
                }
                sb.Append('.');
            }
            else
            {
                sb.Append($"Git unavailable ({(string.IsNullOrWhiteSpace(statusErr) ? "not a git repo" : statusErr.Trim())}).");
            }

            (int logCount, int warnCount, int errCount, string latestLogName) = ScanRecentLogs(canonicalDir);
            if (logCount > 0)
            {
                sb.Append($" Recent logs ({logCount} scanned, latest {latestLogName}): {errCount} error(s), {warnCount} warning(s).");
            }
            else
            {
                sb.Append(" No .log files found.");
            }

            summary = sb.ToString();
            return true;
        }

        /// <summary>
        /// Feature #14 (C2): Read-only structured metrics helper (changed file count + recent .log
        /// errors/warnings) reusing all existing path, symlink, git-config, and trusted-git guards.
        /// Never returns repo paths or file names.
        /// </summary>
        public static bool TryInspectWorkspaceMetrics(
            string rawDir,
            out int changedFilesCount,
            out int logErrors,
            out int logWarnings,
            out string error,
            ProcessRunner runnerOverride = null)
        {
            changedFilesCount = 0;
            logErrors = 0;
            logWarnings = 0;
            if (!TryValidateRepoDirectory(rawDir, out string canonicalDir, out error))
            {
                return false;
            }
            if (!TryValidateGitConfigSafety(canonicalDir, out error))
            {
                return false;
            }

            string gitExe = ResolveTrustedGitExecutablePath(canonicalDir);
            ProcessRunner runner = runnerOverride ?? RunProcessSafe;
            if (!string.IsNullOrEmpty(gitExe) || runnerOverride != null)
            {
                string execPath = !string.IsNullOrEmpty(gitExe) ? gitExe : "git";
                string[] statusArgs = BuildSafeGitArgs("status", "--short", "--ignore-submodules=all");
                (bool stOk, string statusOut, _) = runner(canonicalDir, execPath, statusArgs, ProcessTimeoutMs);
                if (stOk && !string.IsNullOrWhiteSpace(statusOut))
                {
                    changedFilesCount = statusOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
                }
            }

            (_, int warnCount, int errCount, _) = ScanRecentLogs(canonicalDir);
            logWarnings = Math.Max(0, warnCount);
            logErrors = Math.Max(0, errCount);
            error = string.Empty;
            return true;
        }

        private static (int LogCount, int Warnings, int Errors, string LatestName) ScanRecentLogs(string rootDir)
        {
            var candidates = new List<FileInfo>();
            CollectLogFiles(rootDir, candidates);
            string logsSub = Path.Combine(rootDir, "Logs");
            if (!JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(logsSub) && Directory.Exists(logsSub))
            {
                CollectLogFiles(logsSub, candidates);
            }

            if (candidates.Count == 0) return (0, 0, 0, string.Empty);

            candidates.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            int limit = Math.Min(5, candidates.Count);
            int warnings = 0;
            int errors = 0;
            for (int i = 0; i < limit; i++)
            {
                FileInfo fi = candidates[i];
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(fi.FullName))
                {
                    continue;
                }
                if (fi.Length > MaxLogFileBytes) continue;
                try
                {
                    string[] lines = File.ReadAllLines(fi.FullName, Encoding.UTF8);
                    for (int l = 0; l < lines.Length; l++)
                    {
                        string lower = lines[l].ToLowerInvariant();
                        if (lower.Contains("error") || lower.Contains("exception") || lower.Contains("fatal"))
                        {
                            errors++;
                        }
                        else if (lower.Contains("warning"))
                        {
                            warnings++;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    UnityEngine.Debug.LogWarning($"[LocalMcpAdapters] Skipping unreadable log '{fi.Name}': {ex.Message}");
                }
            }

            return (limit, warnings, errors, candidates[0].Name);
        }

        private static void CollectLogFiles(string dir, List<FileInfo> dest)
        {
            try
            {
                if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(dir))
                {
                    return;
                }
                string[] files = Directory.GetFiles(dir, "*.log", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(files[i]))
                    {
                        continue;
                    }
                    var fi = new FileInfo(files[i]);
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                    dest.Add(fi);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogWarning($"[LocalMcpAdapters] Inaccessible log directory '{dir}': {ex.Message}");
            }
        }

        private static readonly string[] AmbientGitEnvKeysToStrip =
        {
            "GIT_DIR",
            "GIT_WORK_TREE",
            "GIT_COMMON_DIR",
            "GIT_CONFIG",
            "GIT_CONFIG_PARAMETERS",
            "GIT_CONFIG_COUNT",
            "GIT_SSH",
            "GIT_SSH_COMMAND",
            "GIT_ASKPASS",
            "GIT_PAGER",
            "GIT_EDITOR",
            "GIT_SEQUENCE_EDITOR",
            "GIT_EXTERNAL_DIFF",
            "GIT_EXEC_PATH",
            "GIT_TEMPLATE_DIR",
            "GIT_INDEX_FILE",
            "GIT_OBJECT_DIRECTORY",
            "GIT_ALTERNATE_OBJECT_DIRECTORIES"
        };

        public static ProcessStartInfo BuildSafeGitProcessStartInfo(
            string workingDir,
            string executable,
            IReadOnlyList<string> args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            for (int i = 0; i < AmbientGitEnvKeysToStrip.Length; i++)
            {
                psi.Environment.Remove(AmbientGitEnvKeysToStrip[i]);
            }
            psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            psi.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
            psi.Environment["GIT_ATTR_NOSYSTEM"] = "1";
            if (args != null)
            {
                for (int i = 0; i < args.Count; i++)
                {
                    psi.ArgumentList.Add(args[i]);
                }
            }
            return psi;
        }

        private static (bool Ok, string StdOut, string StdErr) RunProcessSafe(
            string workingDir,
            string executable,
            IReadOnlyList<string> args,
            int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = BuildSafeGitProcessStartInfo(workingDir, executable, args);

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    return (false, string.Empty, "Failed to start process.");
                }

                Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> stderrTask = proc.StandardError.ReadToEndAsync();

                if (!proc.WaitForExit(Math.Clamp(timeoutMs, 250, 15000)))
                {
                    try
                    {
                        proc.Kill();
                    }
                    catch (InvalidOperationException)
                    {
                        // Process exited before Kill() ran.
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        // Process termination denied or already tearing down.
                    }
                    return (false, string.Empty, $"Process timed out after {timeoutMs}ms.");
                }

                bool drained = Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 500);
                string stdOut = drained || stdoutTask.IsCompletedSuccessfully ? (stdoutTask.Result ?? string.Empty) : string.Empty;
                string stdErr = drained || stderrTask.IsCompletedSuccessfully ? (stderrTask.Result ?? string.Empty) : string.Empty;
                return (proc.ExitCode == 0, stdOut, stdErr);
            }
            catch (Exception ex)
            {
                return (false, string.Empty, ex.Message);
            }
        }
    }

    /// <summary>
    /// Safe canonical-root markdown study notes adapter supporting read-only list/search
    /// and ReadWrite consent-gated note appending.
    /// </summary>
    public static class LocalStudyNotesAdapter
    {
        public const string ListSearchToolName = "notes.list_and_search";
        public const string AppendNoteToolName = "notes.append_note";
        public const int MaxNotesScanned = 50;
        public const int MaxNoteFileBytes = 2 * 1024 * 1024;
        public const int MaxNoteAppendChars = 4000;

        public static bool TryValidateRootDir(string rawDir, out string canonicalRoot, out string error)
        {
            canonicalRoot = string.Empty;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(rawDir))
            {
                error = "Study notes folder is not configured.";
                return false;
            }

            string trimmed = rawDir.Trim();
            if (trimmed.Contains("..", StringComparison.Ordinal))
            {
                error = "Path traversal ('..') is blocked.";
                return false;
            }

            if (LocalIcsCalendarAdapter.HasUnsafeColonOrAds(trimmed))
            {
                error = "NTFS alternate data streams (':') are blocked for study notes folders.";
                return false;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.IsUncOrDevicePath(trimmed))
            {
                error = "UNC and Windows device paths are blocked for study notes folders.";
                return false;
            }

            try
            {
                string full = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                canonicalRoot = (full.Length == 2 && full[1] == ':') ? full + Path.DirectorySeparatorChar : full;
            }
            catch (Exception ex)
            {
                error = $"Invalid study notes folder: {ex.Message}";
                return false;
            }

            if (JoyfulPascal.Miyuki.Core.PathSecurityHelper.HasReparsePointInPath(canonicalRoot))
            {
                error = "Study notes root folder or an ancestor cannot be a symbolic link or junction.";
                return false;
            }

            if (!Directory.Exists(canonicalRoot))
            {
                error = "Study notes folder does not exist.";
                return false;
            }

            return true;
        }

        public static bool TryResolveSafeNotePath(
            string rootDir,
            string relativeNotePath,
            out string fullPath,
            out string error)
        {
            fullPath = string.Empty;
            if (!TryValidateRootDir(rootDir, out string canonicalRoot, out error))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(relativeNotePath))
            {
                error = "Note filename is required.";
                return false;
            }

            string trimmedRel = relativeNotePath.Trim();
            if (trimmedRel.IndexOf(':') >= 0)
            {
                error = "NTFS alternate data streams or drive specifiers (':') are blocked in note filenames.";
                return false;
            }

            if (Path.IsPathRooted(trimmedRel) || trimmedRel.Contains("..", StringComparison.Ordinal))
            {
                error = "Path escape or traversal ('..') outside study notes folder is blocked.";
                return false;
            }

            try
            {
                string combined = Path.GetFullPath(Path.Combine(canonicalRoot, trimmedRel));
                string rootPrefix = canonicalRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                    ? canonicalRoot
                    : canonicalRoot + Path.DirectorySeparatorChar;
                if (!combined.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    error = "Resolved path escapes approved study notes directory.";
                    return false;
                }

                string ext = Path.GetExtension(combined).ToLowerInvariant();
                if (ext != ".md" && ext != ".txt")
                {
                    error = "Only .md or .txt notes are permitted.";
                    return false;
                }

                string relFromRoot = Path.GetRelativePath(canonicalRoot, combined);
                if (string.IsNullOrEmpty(relFromRoot) || relFromRoot == "." || relFromRoot.StartsWith("..", StringComparison.Ordinal))
                {
                    error = "Resolved path escapes approved study notes directory.";
                    return false;
                }

                string[] segments = relFromRoot.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                string probe = canonicalRoot;
                for (int i = 0; i < segments.Length; i++)
                {
                    probe = Path.Combine(probe, segments[i]);
                    if ((Directory.Exists(probe) || File.Exists(probe)) &&
                        (File.GetAttributes(probe) & FileAttributes.ReparsePoint) != 0)
                    {
                        error = "Symbolic links and junctions are blocked inside study notes directory.";
                        return false;
                    }
                }

                fullPath = combined;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool TryListAndSearch(
            string rootDir,
            string query,
            out List<string> matchedSnippets,
            out string summary,
            out string error)
        {
            matchedSnippets = new List<string>();
            summary = string.Empty;
            if (!TryValidateRootDir(rootDir, out string canonicalRoot, out error))
            {
                return false;
            }

            var files = CollectSafeMarkdownFiles(canonicalRoot);
            string needle = string.IsNullOrWhiteSpace(query) ? string.Empty : query.Trim();
            int scanned = Math.Min(MaxNotesScanned, files.Count);

            for (int i = 0; i < scanned; i++)
            {
                string file = files[i];
                var info = new FileInfo(file);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > MaxNoteFileBytes) continue;

                string rel = Path.GetRelativePath(canonicalRoot, file);
                if (needle.Length == 0)
                {
                    matchedSnippets.Add(rel);
                    continue;
                }

                string content = File.ReadAllText(file, Encoding.UTF8);
                int idx = content.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    int start = Math.Max(0, idx - 24);
                    int len = Math.Min(90, content.Length - start);
                    string snippet = content.Substring(start, len).Replace('\r', ' ').Replace('\n', ' ').Trim();
                    matchedSnippets.Add($"{rel}: ...{snippet}...");
                }
            }

            summary = needle.Length == 0
                ? $"Found {files.Count} markdown note(s) in {Path.GetFileName(canonicalRoot)}."
                : $"Found {matchedSnippets.Count} note match(es) for '{needle}'.";
            return true;
        }

        private static List<string> CollectSafeMarkdownFiles(string canonicalRoot)
        {
            var results = new List<string>();
            var pendingDirs = new Queue<string>();
            pendingDirs.Enqueue(canonicalRoot);

            while (pendingDirs.Count > 0)
            {
                string dirPath = pendingDirs.Dequeue();
                try
                {
                    var dirInfo = new DirectoryInfo(dirPath);
                    if (!dirInfo.Exists || (dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    FileInfo[] mdFiles = dirInfo.GetFiles("*.md", SearchOption.TopDirectoryOnly);
                    Array.Sort(mdFiles, (a, b) => string.CompareOrdinal(a.FullName, b.FullName));
                    for (int i = 0; i < mdFiles.Length; i++)
                    {
                        FileInfo fi = mdFiles[i];
                        if ((fi.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            results.Add(fi.FullName);
                        }
                    }

                    DirectoryInfo[] subDirs = dirInfo.GetDirectories("*", SearchOption.TopDirectoryOnly);
                    Array.Sort(subDirs, (a, b) => string.CompareOrdinal(a.FullName, b.FullName));
                    for (int i = 0; i < subDirs.Length; i++)
                    {
                        DirectoryInfo sub = subDirs[i];
                        if ((sub.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            pendingDirs.Enqueue(sub.FullName);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    UnityEngine.Debug.LogWarning($"[LocalMcpAdapters] Skipping inaccessible notes directory '{dirPath}': {ex.Message}");
                }
            }

            return results;
        }

        public static bool TryAppendNote(
            string rootDir,
            string relativeNotePath,
            string noteLine,
            DateTime localNow,
            out string summary,
            out string error)
        {
            summary = string.Empty;
            if (!TryResolveSafeNotePath(rootDir, relativeNotePath, out string fullPath, out error))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(noteLine))
            {
                error = "Note content cannot be empty.";
                return false;
            }

            string trimmedNote = noteLine.Trim();
            if (trimmedNote.Length > MaxNoteAppendChars)
            {
                error = $"Note content exceeds {MaxNoteAppendChars} character safety limit.";
                return false;
            }

            string parentDir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            string stamp = localNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            string formatted = $"- [{stamp}] {trimmedNote}{Environment.NewLine}";
            long appendBytes = Encoding.UTF8.GetByteCount(formatted);

            if (File.Exists(fullPath))
            {
                var existingInfo = new FileInfo(fullPath);
                if ((existingInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    error = "Symbolic links and junctions are blocked for study notes.";
                    return false;
                }
                if (existingInfo.Length + appendBytes > MaxNoteFileBytes)
                {
                    error = $"Target study note exceeds {MaxNoteFileBytes} bytes safety limit.";
                    return false;
                }
            }

            File.AppendAllText(fullPath, formatted, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            summary = $"Appended note to {Path.GetFileName(fullPath)}.";
            return true;
        }
    }
}
