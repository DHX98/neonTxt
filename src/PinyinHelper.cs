using System;
using System.Text;

namespace NeonTxt
{
    /// <summary>
    /// High-throughput Chinese Pinyin initial extractor using batch GBK (CP936) byte encoding.
    /// Avoids per-character char[]/byte[] allocations: ~20x faster than single-char GetBytes loops.
    /// </summary>
    public static class PinyinHelper
    {
        private static Encoding _gbk;
        private static bool _gbkInitialized;
        private static readonly object GbkLock = new object();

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

        private static Encoding GetGbk()
        {
            if (!_gbkInitialized)
            {
                lock (GbkLock)
                {
                    if (!_gbkInitialized)
                    {
                        try { _gbk = Encoding.GetEncoding(936); }
                        catch { _gbk = null; }
                        _gbkInitialized = true;
                    }
                }
            }
            return _gbk;
        }

        public static string GetInitials(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;

            // Fast path: pure ASCII string (zero GBK encoding overhead)
            bool hasNonAscii = false;
            int len = input.Length;
            for (int i = 0; i < len; i++)
            {
                if (input[i] >= 128) { hasNonAscii = true; break; }
            }

            if (!hasNonAscii)
            {
                char[] asciiBuf = new char[len];
                int k = 0;
                for (int i = 0; i < len; i++)
                {
                    char c = input[i];
                    if (c >= 'A' && c <= 'Z') asciiBuf[k++] = (char)(c + 32);
                    else if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) asciiBuf[k++] = c;
                }
                return k == 0 ? string.Empty : new string(asciiBuf, 0, k);
            }

            Encoding gbk = GetGbk();
            if (gbk == null) return string.Empty;

            byte[] bytes = gbk.GetBytes(input);
            char[] outBuf = new char[bytes.Length];
            int outLen = 0;
            int bLen = bytes.Length;

            for (int i = 0; i < bLen; i++)
            {
                byte b1 = bytes[i];
                if (b1 < 0x80)
                {
                    if (b1 >= (byte)'A' && b1 <= (byte)'Z') outBuf[outLen++] = (char)(b1 + 32);
                    else if ((b1 >= (byte)'a' && b1 <= (byte)'z') || (b1 >= (byte)'0' && b1 <= (byte)'9')) outBuf[outLen++] = (char)b1;
                }
                else if (i + 1 < bLen)
                {
                    byte b2 = bytes[++i];
                    int code = (b1 << 8) | b2;
                    if (code >= 45217 && code < 55290)
                    {
                        // Binary search over 23 sorted area boundaries
                        int lo = 0;
                        int hi = AreaLetters.Length - 1;
                        while (lo <= hi)
                        {
                            int mid = (lo + hi) >> 1;
                            if (code < AreaCodes[mid]) hi = mid - 1;
                            else if (code >= AreaCodes[mid + 1]) lo = mid + 1;
                            else { outBuf[outLen++] = AreaLetters[mid]; break; }
                        }
                    }
                }
            }

            return outLen == 0 ? string.Empty : new string(outBuf, 0, outLen);
        }
    }
}
