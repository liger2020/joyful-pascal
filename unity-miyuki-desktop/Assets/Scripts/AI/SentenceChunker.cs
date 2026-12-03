using System;
using System.Collections.Generic;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Incrementally splits streaming LLM text into speakable sentence/clause chunks
    /// so TTS synthesis can start on sentence 1 before generation finishes.
    /// Avoids splitting inside abbreviations (e.g. Mr., Dr., e.g.), decimals, or ellipses.
    /// </summary>
    public sealed class StreamingSentenceExtractor
    {
        private const int DefaultMinClauseChars = 8;

        private static readonly HashSet<string> Abbreviations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mr", "mrs", "ms", "dr", "prof", "sr", "jr", "st", "vs", "etc", "e.g", "i.e", "no", "fig"
        };

        private readonly int _minClauseChars;
        private int _emittedUpTo;

        public int EmittedUpTo => _emittedUpTo;

        public StreamingSentenceExtractor(int minClauseChars = DefaultMinClauseChars)
        {
            _minClauseChars = Math.Max(1, minClauseChars);
        }

        public void Reset()
        {
            _emittedUpTo = 0;
        }

        /// <summary>
        /// Feeds the latest cumulative clean text from the stream and returns zero or more
        /// newly completed sentences ready for immediate TTS enqueueing.
        /// </summary>
        public List<string> FeedCumulativeText(string cumulativeCleanText)
        {
            var results = new List<string>();
            if (string.IsNullOrEmpty(cumulativeCleanText)) return results;

            if (_emittedUpTo > cumulativeCleanText.Length)
            {
                _emittedUpTo = 0;
            }

            int len = cumulativeCleanText.Length;
            int scan = _emittedUpTo;

            while (scan < len)
            {
                char ch = cumulativeCleanText[scan];
                if (!IsSentenceTerminator(ch))
                {
                    scan++;
                    continue;
                }

                // Wait for trailing ellipsis dots or closing quotes before splitting
                int endIdx = scan;
                while (endIdx + 1 < len && (cumulativeCleanText[endIdx + 1] == '.' ||
                                            cumulativeCleanText[endIdx + 1] == '!' ||
                                            cumulativeCleanText[endIdx + 1] == '?' ||
                                            cumulativeCleanText[endIdx + 1] == '"' ||
                                            cumulativeCleanText[endIdx + 1] == '\'' ||
                                            cumulativeCleanText[endIdx + 1] == ')' ||
                                            cumulativeCleanText[endIdx + 1] == '」'))
                {
                    endIdx++;
                }

                // If '.' is at the very end of the stream buffer so far, wait for next token in case of '...' or decimals
                if (ch == '.' && endIdx == len - 1)
                {
                    break;
                }

                if (ch == '.')
                {
                    if (IsDecimalBoundary(cumulativeCleanText, scan) ||
                        IsEllipsis(cumulativeCleanText, scan) ||
                        IsAbbreviation(cumulativeCleanText, scan))
                    {
                        scan = endIdx + 1;
                        continue;
                    }

                    // For ASCII '.', require whitespace or newline after terminator (or CJK)
                    if (endIdx + 1 < len && !char.IsWhiteSpace(cumulativeCleanText[endIdx + 1]))
                    {
                        scan = endIdx + 1;
                        continue;
                    }
                }

                int sliceLen = (endIdx + 1) - _emittedUpTo;
                string candidate = cumulativeCleanText.Substring(_emittedUpTo, sliceLen).Trim();
                if (candidate.Length >= _minClauseChars)
                {
                    results.Add(candidate);
                    _emittedUpTo = endIdx + 1;
                    while (_emittedUpTo < len && char.IsWhiteSpace(cumulativeCleanText[_emittedUpTo]))
                    {
                        _emittedUpTo++;
                    }
                    scan = _emittedUpTo;
                    continue;
                }

                scan = endIdx + 1;
            }

            return results;
        }

        /// <summary>
        /// Flushes any un-emitted tail when the LLM stream completes.
        /// Returns null if everything was already emitted.
        /// </summary>
        public string FlushRemainder(string finalCleanText)
        {
            if (string.IsNullOrEmpty(finalCleanText)) return null;
            if (_emittedUpTo >= finalCleanText.Length) return null;

            string tail = finalCleanText.Substring(_emittedUpTo).Trim();
            _emittedUpTo = finalCleanText.Length;
            return tail.Length > 0 ? tail : null;
        }

        private static bool IsSentenceTerminator(char ch)
        {
            return ch == '.' || ch == '!' || ch == '?' ||
                   ch == '。' || ch == '！' || ch == '？' ||
                   ch == '\n';
        }

        private static bool IsDecimalBoundary(string text, int dotIdx)
        {
            return dotIdx > 0 &&
                   dotIdx + 1 < text.Length &&
                   char.IsDigit(text[dotIdx - 1]) &&
                   char.IsDigit(text[dotIdx + 1]);
        }

        private static bool IsEllipsis(string text, int dotIdx)
        {
            bool prevDot = dotIdx > 0 && text[dotIdx - 1] == '.';
            bool nextDot = dotIdx + 1 < text.Length && text[dotIdx + 1] == '.';
            return prevDot || nextDot;
        }

        private static bool IsAbbreviation(string text, int dotIdx)
        {
            int start = dotIdx - 1;
            while (start >= 0 && (char.IsLetter(text[start]) || text[start] == '.'))
            {
                start--;
            }
            string token = text.Substring(start + 1, dotIdx - (start + 1));
            if (token.Length == 0) return false;
            return Abbreviations.Contains(token) || (token.Length == 1 && char.IsUpper(token[0]));
        }
    }
}
