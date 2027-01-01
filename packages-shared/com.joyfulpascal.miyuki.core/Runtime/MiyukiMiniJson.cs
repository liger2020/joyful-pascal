using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Shared zero-dependency recursive JSON parser and serializer with configurable depth limiting,
    /// full escape/Unicode decoding, and optional non-finite number handling for backup sanitization.
    /// </summary>
    public static class MiyukiMiniJson
    {
        public const int MaxNestingDepth = 64;

        public static bool TryDeserialize(
            string json,
            out object value,
            out string error,
            bool allowNonFiniteLiterals = false,
            int maxDepth = MaxNestingDepth)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "JSON input is empty.";
                return false;
            }

            int clampedMaxDepth = maxDepth > 0 ? maxDepth : MaxNestingDepth;
            var parser = new Parser(json, allowNonFiniteLiterals, clampedMaxDepth);
            if (!parser.TryParseRoot(out value, out error))
            {
                value = null;
                return false;
            }

            error = string.Empty;
            return true;
        }

        public static string Serialize(object value, bool prettyPrint = false)
        {
            var sb = new StringBuilder(256);
            WriteValue(sb, value, prettyPrint, 0);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value, bool prettyPrint, int indent)
        {
            switch (value)
            {
                case null:
                    sb.Append("null");
                    break;
                case string s:
                    WriteString(sb, s);
                    break;
                case bool b:
                    sb.Append(b ? "true" : "false");
                    break;
                case int i:
                    sb.Append(i.ToString(CultureInfo.InvariantCulture));
                    break;
                case long l:
                    sb.Append(l.ToString(CultureInfo.InvariantCulture));
                    break;
                case float f:
                    if (float.IsNaN(f) || float.IsInfinity(f))
                    {
                        sb.Append("0");
                    }
                    else
                    {
                        sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
                    }
                    break;
                case double d:
                    if (double.IsNaN(d) || double.IsInfinity(d))
                    {
                        sb.Append("0");
                    }
                    else
                    {
                        sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                    }
                    break;
                case IDictionary<string, object> dict:
                    WriteObject(sb, dict, prettyPrint, indent);
                    break;
                case IEnumerable enumerable:
                    WriteArray(sb, enumerable, prettyPrint, indent);
                    break;
                default:
                    WriteString(sb, value.ToString());
                    break;
            }
        }

        private static void WriteObject(StringBuilder sb, IDictionary<string, object> dict, bool prettyPrint, int indent)
        {
            sb.Append('{');
            bool first = true;
            foreach (KeyValuePair<string, object> kvp in dict)
            {
                if (!first) sb.Append(',');
                if (prettyPrint)
                {
                    sb.Append('\n');
                    AppendIndent(sb, indent + 1);
                }

                WriteString(sb, kvp.Key ?? string.Empty);
                sb.Append(prettyPrint ? ": " : ":");
                WriteValue(sb, kvp.Value, prettyPrint, indent + 1);
                first = false;
            }

            if (prettyPrint && !first)
            {
                sb.Append('\n');
                AppendIndent(sb, indent);
            }
            sb.Append('}');
        }

        private static void WriteArray(StringBuilder sb, IEnumerable enumerable, bool prettyPrint, int indent)
        {
            sb.Append('[');
            bool first = true;
            foreach (object item in enumerable)
            {
                if (!first) sb.Append(',');
                if (prettyPrint)
                {
                    sb.Append('\n');
                    AppendIndent(sb, indent + 1);
                }

                WriteValue(sb, item, prettyPrint, indent + 1);
                first = false;
            }

            if (prettyPrint && !first)
            {
                sb.Append('\n');
                AppendIndent(sb, indent);
            }
            sb.Append(']');
        }

        private static void AppendIndent(StringBuilder sb, int indent)
        {
            for (int i = 0; i < indent; i++)
            {
                sb.Append("  ");
            }
        }

        private static void WriteString(StringBuilder sb, string str)
        {
            sb.Append('"');
            for (int i = 0; i < str.Length; i++)
            {
                char ch = str[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                        {
                            sb.Append("\\u");
                            sb.Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class Parser
        {
            private readonly string _json;
            private readonly bool _allowNonFiniteLiterals;
            private readonly int _maxDepth;
            private int _pos;

            public Parser(string json, bool allowNonFiniteLiterals, int maxDepth)
            {
                _json = json;
                _allowNonFiniteLiterals = allowNonFiniteLiterals;
                _maxDepth = maxDepth;
                _pos = 0;
            }

            public bool TryParseRoot(out object value, out string error)
            {
                SkipWhitespace();
                if (!TryParseValue(0, out value, out error))
                {
                    return false;
                }

                SkipWhitespace();
                if (_pos < _json.Length)
                {
                    error = $"Unexpected trailing character '{_json[_pos]}' at index {_pos}.";
                    return false;
                }

                return true;
            }

            private bool TryParseValue(int depth, out object value, out string error)
            {
                value = null;
                if (depth > _maxDepth)
                {
                    error = $"JSON exceeds maximum nesting depth of {_maxDepth}.";
                    return false;
                }

                SkipWhitespace();
                if (_pos >= _json.Length)
                {
                    error = "Unexpected end of JSON input.";
                    return false;
                }

                char ch = _json[_pos];
                switch (ch)
                {
                    case '{':
                        return TryParseObject(depth + 1, out value, out error);
                    case '[':
                        return TryParseArray(depth + 1, out value, out error);
                    case '"':
                        if (TryParseString(out string s, out error))
                        {
                            value = s;
                            return true;
                        }
                        return false;
                    case 't':
                        if (MatchLiteral("true"))
                        {
                            value = true;
                            error = string.Empty;
                            return true;
                        }
                        break;
                    case 'f':
                        if (MatchLiteral("false"))
                        {
                            value = false;
                            error = string.Empty;
                            return true;
                        }
                        break;
                    case 'n':
                        if (MatchLiteral("null"))
                        {
                            value = null;
                            error = string.Empty;
                            return true;
                        }
                        break;
                }

                if (_allowNonFiniteLiterals)
                {
                    if (MatchLiteral("NaN"))
                    {
                        value = double.NaN;
                        error = string.Empty;
                        return true;
                    }
                    if (MatchLiteral("Infinity"))
                    {
                        value = double.PositiveInfinity;
                        error = string.Empty;
                        return true;
                    }
                    if (MatchLiteral("-Infinity"))
                    {
                        value = double.NegativeInfinity;
                        error = string.Empty;
                        return true;
                    }
                }

                if (ch == '-' || (ch >= '0' && ch <= '9'))
                {
                    return TryParseNumber(out value, out error);
                }

                error = $"Unexpected token '{ch}' at index {_pos}.";
                return false;
            }

            private bool TryParseObject(int depth, out object result, out string error)
            {
                result = null;
                _pos++; // consume '{'
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);

                SkipWhitespace();
                if (_pos < _json.Length && _json[_pos] == '}')
                {
                    _pos++;
                    result = dict;
                    error = string.Empty;
                    return true;
                }

                while (_pos < _json.Length)
                {
                    SkipWhitespace();
                    if (_pos >= _json.Length || _json[_pos] != '"')
                    {
                        error = $"Expected object property key at index {_pos}.";
                        return false;
                    }

                    if (!TryParseString(out string key, out error))
                    {
                        return false;
                    }

                    SkipWhitespace();
                    if (_pos >= _json.Length || _json[_pos] != ':')
                    {
                        error = $"Expected ':' after property '{key}' at index {_pos}.";
                        return false;
                    }
                    _pos++;

                    if (!TryParseValue(depth, out object val, out error))
                    {
                        return false;
                    }

                    dict[key] = val;

                    SkipWhitespace();
                    if (_pos < _json.Length && _json[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (_pos < _json.Length && _json[_pos] == '}')
                    {
                        _pos++;
                        result = dict;
                        error = string.Empty;
                        return true;
                    }

                    error = $"Expected ',' or '}}' in object at index {_pos}.";
                    return false;
                }

                error = "Unterminated JSON object.";
                return false;
            }

            private bool TryParseArray(int depth, out object result, out string error)
            {
                result = null;
                _pos++; // consume '['
                var list = new List<object>();

                SkipWhitespace();
                if (_pos < _json.Length && _json[_pos] == ']')
                {
                    _pos++;
                    result = list;
                    error = string.Empty;
                    return true;
                }

                while (_pos < _json.Length)
                {
                    if (!TryParseValue(depth, out object item, out error))
                    {
                        return false;
                    }
                    list.Add(item);

                    SkipWhitespace();
                    if (_pos < _json.Length && _json[_pos] == ',')
                    {
                        _pos++;
                        continue;
                    }
                    if (_pos < _json.Length && _json[_pos] == ']')
                    {
                        _pos++;
                        result = list;
                        error = string.Empty;
                        return true;
                    }

                    error = $"Expected ',' or ']' in array at index {_pos}.";
                    return false;
                }

                error = "Unterminated JSON array.";
                return false;
            }

            private bool TryParseString(out string result, out string error)
            {
                result = null;
                _pos++; // consume opening '"'
                var sb = new StringBuilder();

                while (_pos < _json.Length)
                {
                    char ch = _json[_pos++];
                    if (ch == '"')
                    {
                        result = sb.ToString();
                        error = string.Empty;
                        return true;
                    }

                    if (ch == '\\')
                    {
                        if (_pos >= _json.Length)
                        {
                            error = "Unterminated escape sequence in string.";
                            return false;
                        }

                        char esc = _json[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (_pos + 4 > _json.Length ||
                                    !int.TryParse(_json.Substring(_pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codeUnit))
                                {
                                    error = $"Invalid \\uXXXX escape sequence at index {_pos}.";
                                    return false;
                                }
                                _pos += 4;
                                sb.Append((char)codeUnit);
                                break;
                            default:
                                error = $"Unsupported escape '\\{esc}' at index {_pos - 1}.";
                                return false;
                        }
                    }
                    else if (ch < 0x20)
                    {
                        error = $"Unescaped control character 0x{(int)ch:X2} in JSON string.";
                        return false;
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }

                error = "Unterminated JSON string.";
                return false;
            }

            private bool TryParseNumber(out object result, out string error)
            {
                result = null;
                int start = _pos;
                bool isFloat = false;

                if (_json[_pos] == '-') _pos++;
                if (_pos >= _json.Length || !char.IsDigit(_json[_pos]))
                {
                    error = $"Invalid number at index {start}.";
                    return false;
                }

                while (_pos < _json.Length && char.IsDigit(_json[_pos])) _pos++;

                if (_pos < _json.Length && _json[_pos] == '.')
                {
                    isFloat = true;
                    _pos++;
                    if (_pos >= _json.Length || !char.IsDigit(_json[_pos]))
                    {
                        error = $"Invalid fractional number at index {start}.";
                        return false;
                    }
                    while (_pos < _json.Length && char.IsDigit(_json[_pos])) _pos++;
                }

                if (_pos < _json.Length && (_json[_pos] == 'e' || _json[_pos] == 'E'))
                {
                    isFloat = true;
                    _pos++;
                    if (_pos < _json.Length && (_json[_pos] == '+' || _json[_pos] == '-')) _pos++;
                    if (_pos >= _json.Length || !char.IsDigit(_json[_pos]))
                    {
                        error = $"Invalid exponent in number at index {start}.";
                        return false;
                    }
                    while (_pos < _json.Length && char.IsDigit(_json[_pos])) _pos++;
                }

                string token = _json.Substring(start, _pos - start);
                if (!isFloat && long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long lVal))
                {
                    result = lVal;
                    error = string.Empty;
                    return true;
                }

                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double dVal))
                {
                    result = dVal;
                    error = string.Empty;
                    return true;
                }

                if (_allowNonFiniteLiterals && (token.Contains("e") || token.Contains("E")))
                {
                    result = token.StartsWith("-", StringComparison.Ordinal)
                        ? double.NegativeInfinity
                        : double.PositiveInfinity;
                    error = string.Empty;
                    return true;
                }

                error = $"Number '{token}' could not be parsed.";
                return false;
            }

            private bool MatchLiteral(string literal)
            {
                if (_pos + literal.Length > _json.Length) return false;
                if (string.CompareOrdinal(_json, _pos, literal, 0, literal.Length) != 0) return false;
                _pos += literal.Length;
                return true;
            }

            private void SkipWhitespace()
            {
                while (_pos < _json.Length && char.IsWhiteSpace(_json[_pos]))
                {
                    _pos++;
                }
            }
        }
    }
}
