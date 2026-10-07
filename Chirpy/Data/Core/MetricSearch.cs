using System;
using System.Collections.Generic;
using System.Linq;

namespace Chirpy.Data
{
    // Keyword search over metric ids, titles, descriptions and their topics,
    // for the search tool and for suggestions when the model names a metric
    // that doesn't exist.
    public static class MetricSearch
    {
        private static readonly char[] kSeparators = { ' ', '.', ',', '-', '_', '/', '(', ')', '\'', '"', '?', '!', ':', ';' };

        // Common words that would otherwise match everything.
        private static readonly HashSet<string> kStopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a", "an", "the", "of", "in", "my", "is", "are", "how", "many", "much", "what", "per", "and", "or", "to", "for", "city", "number",
        };

        public static List<Metric> Search(IEnumerable<Metric> metrics, string text, int max)
        {
            var words = Words(text).Where(w => !kStopWords.Contains(w)).ToList();
            if (words.Count == 0) return new List<Metric>();

            return metrics
                .Select(m => (metric: m, score: Score(m, words)))
                .Where(x => x.score > 0)
                .OrderByDescending(x => x.score)
                .ThenBy(x => x.metric.Id.Length)
                .Take(max)
                .Select(x => x.metric)
                .ToList();
        }

        // Ids close to an unknown one: ids containing it (or contained in it)
        // first, then the smallest edit distances.
        public static List<string> Suggest(IEnumerable<Metric> metrics, string id, int max)
        {
            var wanted = (id ?? "").Trim().ToLowerInvariant();
            return metrics
                .Select(m => m.Id)
                .Select(candidate =>
                {
                    var lower = candidate.ToLowerInvariant();
                    var contains = wanted.Length > 0 && (lower.Contains(wanted) || wanted.Contains(lower));
                    return (candidate, rank: contains ? 0 : 1, distance: EditDistance(wanted, lower));
                })
                .OrderBy(x => x.rank)
                .ThenBy(x => x.distance)
                .Take(max)
                .Select(x => x.candidate)
                .ToList();
        }

        // Exact word matches in the id or title count most; prefix matches
        // ("passenger" in "passengers") less; the description and topic least.
        private static int Score(Metric metric, List<string> words)
        {
            var nameWords = Words(metric.Id + " " + SplitCamel(metric.Id) + " " + metric.Title).ToList();
            var otherWords = Words(metric.Description + " " + metric.Topic?.Id + " " + metric.Topic?.Description).ToList();
            var score = 0;
            foreach (var word in words)
            {
                if (nameWords.Contains(word)) score += 6;
                else if (nameWords.Any(n => n.StartsWith(word) || word.StartsWith(n) && n.Length >= 4)) score += 4;
                else if (otherWords.Contains(word)) score += 2;
                else if (otherWords.Any(n => n.StartsWith(word))) score += 1;
            }
            return score;
        }

        private static IEnumerable<string> Words(string text) =>
            (text ?? "").ToLowerInvariant().Split(kSeparators, StringSplitOptions.RemoveEmptyEntries);

        // "passengerCountBus" -> "passenger Count Bus".
        private static string SplitCamel(string id)
        {
            var chars = new List<char>();
            foreach (var c in id)
            {
                if (char.IsUpper(c)) chars.Add(' ');
                chars.Add(c);
            }
            return new string(chars.ToArray());
        }

        private static int EditDistance(string a, string b)
        {
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (var j = 0; j <= b.Length; j++) previous[j] = j;
            for (var i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                }
                var swap = previous;
                previous = current;
                current = swap;
            }
            return previous[b.Length];
        }
    }
}
