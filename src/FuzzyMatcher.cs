using System;
using System.Collections.Generic;

namespace NeonTxt
{
    public class SearchResult
    {
        public NoteItem Item { get; set; }
        public double Score { get; set; }
        public string Snippet { get; set; }
    }

    /// <summary>
    /// High-speed, near-zero-allocation fuzzy search engine using precomputed lowercase
    /// fields and packed 32-bit character bigrams (no HashSet/Substring churn per note).
    /// </summary>
    public static class FuzzyMatcher
    {
        private struct PreparedTerm
        {
            public string Text;
            public bool IsAsciiAlphaNum;
            public int[] UniqueBigrams;
        }

        public static List<SearchResult> Search(
            List<NoteItem> notes,
            string query,
            string indexMode,
            string bucketFilter,
            string categoryFilter,
            string dateFilter,
            string dateRangeFilter)
        {
            bool isDateMode = (indexMode == "date");
            bool filterDateExact = isDateMode && !string.IsNullOrEmpty(dateFilter) && dateFilter != "全部日期";
            bool filterDateToday = isDateMode && !filterDateExact && dateRangeFilter == "today";
            bool filterDateWeek = isDateMode && !filterDateExact && dateRangeFilter == "week";
            string todayStr = filterDateToday ? DateTime.Now.ToString("yyyy-MM-dd") : null;
            string weekCutoffStr = filterDateWeek ? DateTime.Now.AddDays(-6).ToString("yyyy-MM-dd") : null;

            bool filterBucket = !isDateMode && !string.IsNullOrEmpty(bucketFilter) && bucketFilter != "all";
            bool filterCategory = !isDateMode && !string.IsNullOrEmpty(categoryFilter) && categoryFilter != "全部分类";

            string trimmed = (query ?? string.Empty).Trim();
            int nCount = notes.Count;

            if (trimmed.Length == 0)
            {
                var plain = new List<SearchResult>(nCount);
                for (int i = 0; i < nCount; i++)
                {
                    NoteItem n = notes[i];
                    if (!MatchesFilters(n, filterDateExact, dateFilter, filterDateToday, todayStr, filterDateWeek, weekCutoffStr, filterBucket, bucketFilter, filterCategory, categoryFilter))
                    {
                        continue;
                    }
                    plain.Add(new SearchResult
                    {
                        Item = n,
                        Score = 0,
                        Snippet = !string.IsNullOrEmpty(n.Summary) ? n.Summary : n.PreviewLine
                    });
                }

                if (isDateMode)
                {
                    plain.Sort(delegate(SearchResult a, SearchResult b)
                    {
                        int dCmp = string.CompareOrdinal(b.Item.NoteDate ?? "", a.Item.NoteDate ?? "");
                        if (dCmp != 0) return dCmp;
                        return b.Item.ModifiedAt.CompareTo(a.Item.ModifiedAt);
                    });
                }
                return plain;
            }

            string[] rawTerms = trimmed
                .ToLowerInvariant()
                .Split(new char[] { ' ', '\t', '　' }, StringSplitOptions.RemoveEmptyEntries);

            PreparedTerm[] terms = new PreparedTerm[rawTerms.Length];
            for (int i = 0; i < rawTerms.Length; i++)
            {
                string rt = rawTerms[i];
                terms[i] = new PreparedTerm
                {
                    Text = rt,
                    IsAsciiAlphaNum = IsAsciiAlphaNum(rt),
                    UniqueBigrams = BuildUniqueBigrams(rt)
                };
            }

            DateTime now = DateTime.Now;
            var strictMatches = new List<SearchResult>(Math.Min(nCount, 64));
            var partialMatches = new List<SearchResult>(Math.Min(nCount, 32));

            for (int i = 0; i < nCount; i++)
            {
                NoteItem note = notes[i];
                if (!MatchesFilters(note, filterDateExact, dateFilter, filterDateToday, todayStr, filterDateWeek, weekCutoffStr, filterBucket, bucketFilter, filterCategory, categoryFilter))
                {
                    continue;
                }

                double totalScore = 0;
                int matchedTermCount = 0;
                string bestSnippet = null;

                for (int t = 0; t < terms.Length; t++)
                {
                    string termSnippet;
                    double s = ScoreTerm(note, ref terms[t], out termSnippet);
                    if (s > 0)
                    {
                        matchedTermCount++;
                        totalScore += s;
                        if (bestSnippet == null && !string.IsNullOrEmpty(termSnippet))
                        {
                            bestSnippet = termSnippet;
                        }
                    }
                }

                if (matchedTermCount == terms.Length)
                {
                    strictMatches.Add(new SearchResult
                    {
                        Item = note,
                        Score = totalScore + RecencyBonus(now, note.ModifiedAt),
                        Snippet = bestSnippet ?? (!string.IsNullOrEmpty(note.Summary) ? note.Summary : note.PreviewLine)
                    });
                }
                else if (matchedTermCount > 0 && strictMatches.Count == 0)
                {
                    partialMatches.Add(new SearchResult
                    {
                        Item = note,
                        Score = totalScore * 0.5 + matchedTermCount * 15.0 + RecencyBonus(now, note.ModifiedAt),
                        Snippet = bestSnippet ?? (!string.IsNullOrEmpty(note.Summary) ? note.Summary : note.PreviewLine)
                    });
                }
            }

            List<SearchResult> results = strictMatches.Count > 0 ? strictMatches : partialMatches;
            results.Sort(delegate(SearchResult a, SearchResult b)
            {
                int cmp = b.Score.CompareTo(a.Score);
                if (cmp != 0) return cmp;
                return b.Item.ModifiedAt.CompareTo(a.Item.ModifiedAt);
            });
            return results;
        }

        private static bool MatchesFilters(
            NoteItem n,
            bool filterDateExact, string dateFilter,
            bool filterDateToday, string todayStr,
            bool filterDateWeek, string weekCutoffStr,
            bool filterBucket, string bucketFilter,
            bool filterCategory, string categoryFilter)
        {
            if (filterDateExact && !string.Equals(n.NoteDate, dateFilter, StringComparison.Ordinal)) return false;
            if (filterDateToday && !string.Equals(n.NoteDate, todayStr, StringComparison.Ordinal)) return false;
            if (filterDateWeek && string.CompareOrdinal(n.NoteDate ?? "", weekCutoffStr) < 0) return false;
            if (filterBucket && !string.Equals(n.Bucket, bucketFilter, StringComparison.OrdinalIgnoreCase)) return false;
            if (filterCategory && !string.Equals(n.Category, categoryFilter, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private static double RecencyBonus(DateTime now, DateTime modifiedAt)
        {
            double days = (now - modifiedAt).TotalDays;
            if (days < 0.0) days = 0.0;
            double penalty = days * 0.2;
            return penalty >= 5.0 ? 0.0 : (5.0 - penalty);
        }

        private static double ScoreTerm(NoteItem note, ref PreparedTerm pt, out string snippet)
        {
            snippet = null;
            double best = 0;
            string term = pt.Text;

            string titleLower = note.TitleLower ?? string.Empty;
            string fileLower = note.FileNameLower ?? string.Empty;
            string catLower = note.CategoryLower ?? string.Empty;
            string dateLower = note.DateLower ?? string.Empty;
            string sumLower = note.SummaryLower ?? string.Empty;
            string tagsLower = note.TagsLower ?? string.Empty;

            int idx = titleLower.IndexOf(term, StringComparison.Ordinal);
            if (idx >= 0)
            {
                best = idx == 0 ? 130.0 : 105.0;
            }
            else if (fileLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                best = 92.0;
            }

            if (best < 98.0 && catLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                double cs = (catLower.Length == term.Length) ? 98.0 : 82.0;
                if (cs > best) best = cs;
            }
            if (best < 85.0 && dateLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                best = 85.0;
            }
            if (best < 76.0 && tagsLower.Length > 0 && tagsLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                best = 76.0;
            }
            if (sumLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                if (62.0 > best) best = 62.0;
                snippet = note.Summary;
            }

            if (pt.IsAsciiAlphaNum && best < 78.0)
            {
                string pyTitle = note.PinyinTitle ?? string.Empty;
                string pyCat = note.PinyinCategory ?? string.Empty;
                if (pyTitle.IndexOf(term, StringComparison.Ordinal) >= 0)
                {
                    double ps = pyTitle.StartsWith(term, StringComparison.Ordinal) ? 78.0 : 66.0;
                    if (ps > best) best = ps;
                }
                else if (pyCat.IndexOf(term, StringComparison.Ordinal) >= 0)
                {
                    if (64.0 > best) best = 64.0;
                }
                else if (best < 44.0 && term.Length >= 2 && IsSubsequence(term, note.PinyinCombined ?? string.Empty))
                {
                    best = 44.0;
                }
            }

            if (best < 48.0 && term.Length >= 2 && IsSubsequence(term, note.HeaderCombinedLower ?? string.Empty))
            {
                best = 48.0;
            }

            string body = note.BodyText;
            if (body != null && body.Length > 0 && (best < 40.0 || snippet == null))
            {
                int bodyIdx = body.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (bodyIdx >= 0)
                {
                    if (40.0 > best) best = 40.0;
                    snippet = ExtractContextSnippet(body, bodyIdx, term.Length);
                }
            }

            if (best == 0 && pt.UniqueBigrams != null && pt.UniqueBigrams.Length > 0)
            {
                double sim = FastBigramDice(pt.UniqueBigrams, titleLower, catLower, sumLower);
                if (sim >= 0.34)
                {
                    best = sim * 38.0;
                }
            }

            return best;
        }

        private static bool IsAsciiAlphaNum(string s)
        {
            int len = s.Length;
            if (len == 0) return false;
            for (int i = 0; i < len; i++)
            {
                char c = s[i];
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return false;
            }
            return true;
        }

        private static bool IsSubsequence(string needle, string haystack)
        {
            int nLen = needle.Length;
            int hLen = haystack.Length;
            if (nLen > hLen) return false;
            int j = 0;
            char target = needle[0];
            for (int i = 0; i < hLen; i++)
            {
                if (haystack[i] == target)
                {
                    j++;
                    if (j == nLen) return true;
                    target = needle[j];
                }
            }
            return false;
        }

        private static int[] BuildUniqueBigrams(string term)
        {
            if (term.Length < 2) return null;
            int max = term.Length - 1;
            int[] tmp = new int[max];
            int count = 0;
            for (int i = 0; i < max; i++)
            {
                int packed = ((int)term[i] << 16) | (int)term[i + 1];
                bool dup = false;
                for (int j = 0; j < count; j++)
                {
                    if (tmp[j] == packed) { dup = true; break; }
                }
                if (!dup) tmp[count++] = packed;
            }
            if (count == max) return tmp;
            int[] exact = new int[count];
            Array.Copy(tmp, exact, count);
            return exact;
        }

        private static double FastBigramDice(int[] qBigrams, string s1, string s2, string s3)
        {
            int hits = 0;
            int total = qBigrams.Length;
            for (int i = 0; i < total; i++)
            {
                int bg = qBigrams[i];
                char c0 = (char)(bg >> 16);
                char c1 = (char)(bg & 0xFFFF);
                if (ContainsPair(s1, c0, c1) || ContainsPair(s2, c0, c1) || ContainsPair(s3, c0, c1))
                {
                    hits++;
                }
            }
            return (double)hits / (double)total;
        }

        private static bool ContainsPair(string s, char c0, char c1)
        {
            int limit = s.Length - 1;
            for (int i = 0; i < limit; i++)
            {
                if (s[i] == c0 && s[i + 1] == c1) return true;
            }
            return false;
        }

        private static string ExtractContextSnippet(string body, int matchIndex, int matchLen)
        {
            int start = Math.Max(0, matchIndex - 18);
            int end = Math.Min(body.Length, matchIndex + matchLen + 42);
            int span = end - start;
            char[] buf = new char[span];
            for (int i = 0; i < span; i++)
            {
                char c = body[start + i];
                buf[i] = (c == '\r' || c == '\n' || c == '\t') ? ' ' : c;
            }
            string raw = new string(buf).Trim();
            if (start > 0 && end < body.Length) return "…" + raw + "…";
            if (start > 0) return "…" + raw;
            if (end < body.Length) return raw + "…";
            return raw;
        }
    }
}
