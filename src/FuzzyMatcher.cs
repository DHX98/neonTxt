using System;
using System.Collections.Generic;
using System.Linq;

namespace NeonTxt
{
    public class SearchResult
    {
        public NoteItem Item { get; set; }
        public double Score { get; set; }
        public string Snippet { get; set; }
    }

    public static class FuzzyMatcher
    {
        public static List<SearchResult> Search(
            List<NoteItem> notes,
            string query,
            string indexMode,
            string bucketFilter,
            string categoryFilter,
            string dateFilter,
            string dateRangeFilter)
        {
            IEnumerable<NoteItem> filtered = notes;

            if (indexMode == "date")
            {
                if (!string.IsNullOrEmpty(dateFilter) && dateFilter != "全部日期")
                {
                    filtered = filtered.Where(n => string.Equals(n.NoteDate, dateFilter, StringComparison.OrdinalIgnoreCase));
                }
                else if (dateRangeFilter == "today")
                {
                    string today = DateTime.Now.ToString("yyyy-MM-dd");
                    filtered = filtered.Where(n => string.Equals(n.NoteDate, today, StringComparison.OrdinalIgnoreCase));
                }
                else if (dateRangeFilter == "week")
                {
                    string cutoff = DateTime.Now.AddDays(-6).ToString("yyyy-MM-dd");
                    filtered = filtered.Where(n => string.CompareOrdinal(n.NoteDate ?? "", cutoff) >= 0);
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(bucketFilter) && bucketFilter != "all")
                {
                    filtered = filtered.Where(n => string.Equals(n.Bucket, bucketFilter, StringComparison.OrdinalIgnoreCase));
                }
                if (!string.IsNullOrEmpty(categoryFilter) && categoryFilter != "全部分类")
                {
                    filtered = filtered.Where(n => string.Equals(n.Category, categoryFilter, StringComparison.OrdinalIgnoreCase));
                }
            }

            string trimmed = (query ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                var plain = filtered.Select(n => new SearchResult
                {
                    Item = n,
                    Score = 0,
                    Snippet = !string.IsNullOrEmpty(n.Summary) ? n.Summary : n.PreviewLine
                }).ToList();

                if (indexMode == "date")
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

            string[] terms = trimmed
                .ToLowerInvariant()
                .Split(new char[] { ' ', '\t', '　' }, StringSplitOptions.RemoveEmptyEntries);

            var strictMatches = new List<SearchResult>();
            var partialMatches = new List<SearchResult>();

            foreach (NoteItem note in filtered)
            {
                double totalScore = 0;
                int matchedTermCount = 0;
                string bestSnippet = null;

                for (int i = 0; i < terms.Length; i++)
                {
                    string term = terms[i];
                    string termSnippet;
                    double s = ScoreTerm(note, term, out termSnippet);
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
                        Score = totalScore + RecencyBonus(note.ModifiedAt),
                        Snippet = bestSnippet ?? (!string.IsNullOrEmpty(note.Summary) ? note.Summary : note.PreviewLine)
                    });
                }
                else if (matchedTermCount > 0)
                {
                    partialMatches.Add(new SearchResult
                    {
                        Item = note,
                        Score = totalScore * 0.5 + matchedTermCount * 15.0 + RecencyBonus(note.ModifiedAt),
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

        private static double RecencyBonus(DateTime modifiedAt)
        {
            double days = Math.Max(0.0, (DateTime.Now - modifiedAt).TotalDays);
            return Math.Max(0.0, 5.0 - Math.Min(5.0, days * 0.2));
        }

        private static double ScoreTerm(NoteItem note, string term, out string snippet)
        {
            snippet = null;
            double best = 0;

            string titleLower = (note.DisplayTitle ?? "").ToLowerInvariant();
            string fileLower = (note.FileName ?? "").ToLowerInvariant();
            string catLower = (note.Category ?? "").ToLowerInvariant();
            string dateLower = (note.NoteDate ?? "").ToLowerInvariant();
            string sumLower = (note.Summary ?? "").ToLowerInvariant();
            string tagsJoined = (note.Tags != null && note.Tags.Count > 0)
                ? string.Join(" ", note.Tags).ToLowerInvariant()
                : "";

            int idx = titleLower.IndexOf(term, StringComparison.Ordinal);
            if (idx >= 0)
            {
                best = Math.Max(best, idx == 0 ? 130.0 : 105.0);
            }
            else if (fileLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                best = Math.Max(best, 92.0);
            }

            if (catLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                best = Math.Max(best, catLower == term ? 98.0 : 82.0);
            }
            if (dateLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                best = Math.Max(best, 85.0);
            }
            if (tagsJoined.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                best = Math.Max(best, 76.0);
            }

            if (sumLower.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                best = Math.Max(best, 62.0);
                snippet = note.Summary;
            }

            if (IsAsciiAlphaNum(term))
            {
                string pyTitle = note.PinyinTitle ?? "";
                string pyCat = note.PinyinCategory ?? "";
                if (pyTitle.IndexOf(term, StringComparison.Ordinal) >= 0)
                {
                    best = Math.Max(best, pyTitle.StartsWith(term, StringComparison.Ordinal) ? 78.0 : 66.0);
                }
                else if (pyCat.IndexOf(term, StringComparison.Ordinal) >= 0)
                {
                    best = Math.Max(best, 64.0);
                }
                else if (term.Length >= 2 && IsSubsequence(term, pyTitle + pyCat))
                {
                    best = Math.Max(best, 44.0);
                }
            }

            string headerCombined = titleLower + " " + catLower + " " + dateLower + " " + tagsJoined;
            if (best < 50.0 && term.Length >= 2 && IsSubsequence(term, headerCombined))
            {
                best = Math.Max(best, 48.0);
            }

            string body = note.BodyText ?? "";
            if (body.Length > 0)
            {
                int bodyIdx = body.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (bodyIdx >= 0)
                {
                    best = Math.Max(best, 40.0);
                    snippet = ExtractContextSnippet(body, bodyIdx, term.Length);
                }
            }

            if (best == 0 && term.Length >= 2)
            {
                double sim = BigramDice(term, titleLower + catLower + sumLower);
                if (sim >= 0.34)
                {
                    best = sim * 38.0;
                }
            }

            return best;
        }

        private static bool IsAsciiAlphaNum(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return false;
            }
            return s.Length > 0;
        }

        private static bool IsSubsequence(string needle, string haystack)
        {
            int j = 0;
            for (int i = 0; i < haystack.Length && j < needle.Length; i++)
            {
                if (haystack[i] == needle[j]) j++;
            }
            return j == needle.Length;
        }

        private static double BigramDice(string query, string target)
        {
            if (query.Length < 2 || target.Length < 2) return 0;
            var qBigrams = new HashSet<string>();
            for (int i = 0; i < query.Length - 1; i++)
            {
                qBigrams.Add(query.Substring(i, 2));
            }
            int hits = 0;
            foreach (string bg in qBigrams)
            {
                if (target.IndexOf(bg, StringComparison.Ordinal) >= 0) hits++;
            }
            return (double)hits / (double)qBigrams.Count;
        }

        private static string ExtractContextSnippet(string body, int matchIndex, int matchLen)
        {
            int start = Math.Max(0, matchIndex - 18);
            int end = Math.Min(body.Length, matchIndex + matchLen + 42);
            string raw = body.Substring(start, end - start)
                .Replace("\r\n", " ")
                .Replace("\n", " ")
                .Replace("\t", " ")
                .Trim();
            string prefix = start > 0 ? "…" : "";
            string suffix = end < body.Length ? "…" : "";
            return prefix + raw + suffix;
        }
    }
}
