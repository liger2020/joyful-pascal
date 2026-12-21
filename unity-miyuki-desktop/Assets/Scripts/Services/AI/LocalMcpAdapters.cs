using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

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

            string tmpPath = canonical + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(tmpPath, outBytes);
                if (File.Exists(canonical))
                {
                    File.Replace(tmpPath, canonical, null);
                }
                else
                {
                    File.Move(tmpPath, canonical);
                }
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch (IOException) { }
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

            try
            {
                canonicalDir = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                error = $"Invalid directory path: {ex.Message}";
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
            "-c", "diff.external=",
            "-c", "core.pager=cat",
            "--no-optional-locks"
        };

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
                string[] statusArgs = BuildSafeGitArgs("status", "--short");
                string[] diffArgs = BuildSafeGitArgs("diff", "--no-ext-diff", "--stat");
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

        private static (int LogCount, int Warnings, int Errors, string LatestName) ScanRecentLogs(string rootDir)
        {
            var candidates = new List<FileInfo>();
            CollectLogFiles(rootDir, candidates);
            string logsSub = Path.Combine(rootDir, "Logs");
            if (Directory.Exists(logsSub))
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
                    UnityEngine.Debug.LogWarning($"[LocalMcpAdapters] Skipping unreadable log '{fi.FullName}': {ex.Message}");
                }
            }

            return (limit, warnings, errors, candidates[0].Name);
        }

        private static void CollectLogFiles(string dir, List<FileInfo> dest)
        {
            try
            {
                string[] files = Directory.GetFiles(dir, "*.log", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    dest.Add(new FileInfo(files[i]));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogWarning($"[LocalMcpAdapters] Inaccessible log directory '{dir}': {ex.Message}");
            }
        }

        private static (bool Ok, string StdOut, string StdErr) RunProcessSafe(
            string workingDir,
            string executable,
            IReadOnlyList<string> args,
            int timeoutMs)
        {
            try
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
                if (args != null)
                {
                    for (int i = 0; i < args.Count; i++)
                    {
                        psi.ArgumentList.Add(args[i]);
                    }
                }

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

            try
            {
                canonicalRoot = Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex)
            {
                error = $"Invalid study notes folder: {ex.Message}";
                return false;
            }

            if (!Directory.Exists(canonicalRoot))
            {
                error = "Study notes folder does not exist.";
                return false;
            }

            if ((File.GetAttributes(canonicalRoot) & FileAttributes.ReparsePoint) != 0)
            {
                error = "Study notes root folder cannot be a symbolic link or junction.";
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
            if (Path.IsPathRooted(trimmedRel) || trimmedRel.Contains("..", StringComparison.Ordinal))
            {
                error = "Path escape or traversal ('..') outside study notes folder is blocked.";
                return false;
            }

            try
            {
                string combined = Path.GetFullPath(Path.Combine(canonicalRoot, trimmedRel));
                string rootPrefix = canonicalRoot + Path.DirectorySeparatorChar;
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
