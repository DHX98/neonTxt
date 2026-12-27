using System;
using System.Text;

namespace NeonTxt
{
    public static class PinyinHelper
    {
        private static readonly Encoding GbkEncoding;
        private static readonly int[] AreaCodes = new int[]
        {
            45217, 45253, 45761, 46318, 46826, 47010, 47297, 47614,
            48119, 49062, 49324, 49896, 50371, 50614, 50622, 50906,
            51387, 51446, 52218, 52698, 52980, 53689, 54481, 55290
        };
        private static readonly char[] AreaLetters = new char[]
        {
            'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h',
            'j', 'k', 'l', 'm', 'n', 'o', 'p', 'q',
            'r', 's', 't', 'w', 'x', 'y', 'z'
        };

        static PinyinHelper()
        {
            try
            {
                GbkEncoding = Encoding.GetEncoding(936);
            }
            catch
            {
                GbkEncoding = null;
            }
        }

        public static string GetInitials(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            StringBuilder sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                if (ch < 128)
                {
                    if (char.IsLetterOrDigit(ch))
                    {
                        sb.Append(char.ToLowerInvariant(ch));
                    }
                    continue;
                }
                char initial = GetHanziInitial(ch);
                if (initial != '\0')
                {
                    sb.Append(initial);
                }
            }
            return sb.ToString();
        }

        private static char GetHanziInitial(char ch)
        {
            if (GbkEncoding == null) return '\0';
            try
            {
                byte[] bytes = GbkEncoding.GetBytes(new char[] { ch });
                if (bytes == null || bytes.Length != 2) return '\0';
                int code = bytes[0] * 256 + bytes[1];
                if (code < AreaCodes[0] || code >= AreaCodes[AreaCodes.Length - 1])
                {
                    return '\0';
                }
                for (int i = 0; i < AreaLetters.Length; i++)
                {
                    if (code >= AreaCodes[i] && code < AreaCodes[i + 1])
                    {
                        return AreaLetters[i];
                    }
                }
            }
            catch { }
            return '\0';
        }
    }
}
