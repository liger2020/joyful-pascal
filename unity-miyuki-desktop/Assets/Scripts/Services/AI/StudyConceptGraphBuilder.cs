using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using JoyfulPascal.Desktop.Storage;

namespace JoyfulPascal.Desktop.AI
{
    /// <summary>
    /// Deterministic Concept Knowledge-Graph extractor &amp; 1-hop retrieval expander for Round 3 (#10 / U11).
    /// Extracts headings, technical/math/code concepts, builds co-occurrence &amp; prerequisite edges,
    /// computes live FSRS mastery scores per concept, and surfaces weakest concept clusters for targeted drills.
    /// </summary>
    public static class StudyConceptGraphBuilder
    {
        private static readonly Regex CapitalizedPhraseRegex = new Regex(
            @"\b[A-Z][a-zA-Z0-9]{2,}(?:\s+[A-Z][a-zA-Z0-9]{2,}){0,2}\b",
            RegexOptions.Compiled);

        private static readonly Regex CodeOrSnakeRegex = new Regex(
            @"\b(?:[a-z]+(?:[A-Z][a-z0-9]+)+|[a-zA-Z][a-zA-Z0-9]*_[a-zA-Z0-9_]+)\b",
            RegexOptions.Compiled);

        private static readonly Regex KeywordRegex = new Regex(
            @"\b[a-zA-Z][a-zA-Z0-9_-]{4,32}\b",
            RegexOptions.Compiled);

        private static readonly HashSet<string> Stopwords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "about", "above", "after", "again", "against", "almost", "already", "always", "among", "another",
            "around", "because", "before", "being", "below", "between", "cannot", "chapter", "clearly", "common",
            "could", "document", "during", "every", "example", "explains", "figure", "first", "found", "general",
            "given", "great", "group", "having", "image", "important", "include", "includes", "including", "inside",
            "instead", "large", "later", "learn", "local", "makes", "many", "means", "might", "never", "notes",
            "number", "often", "order", "other", "overview", "pages", "parts", "place", "point", "rather", "really",
            "right", "second", "section", "several", "should", "shown", "shows", "simple", "since", "small", "some",
            "something", "still", "study", "summary", "system", "table", "their", "there", "these", "thing", "think",
            "those", "three", "through", "today", "under", "until", "using", "value", "values", "very", "where",
            "which", "while", "whose", "within", "without", "would", "write", "written", "batch", "sentence", "unique"
        };

        private static readonly HashSet<string> GenericHeadings = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "document", "overview", "general", "notes", "summary", "introduction", "untitled", "page", "image ocr"
        };

        public static string NormalizeConceptId(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return string.Empty;
            var sb = new StringBuilder(40);
            sb.Append("c_");
            bool prevUnderscore = true;
            string trimmed = label.Trim().ToLowerInvariant();
            for (int i = 0; i < trimmed.Length && sb.Length < 40; i++)
            {
                char ch = trimmed[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string id = sb.ToString().TrimEnd('_');
            return id.Length >= 4 ? id : string.Empty;
        }

        public static List<(string ConceptId, string Label)> ExtractChunkConcepts(string sectionHeading, string chunkText, int maxConcepts = 6)
        {
            var result = new List<(string ConceptId, string Label)>(maxConcepts);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void TryAdd(string rawLabel)
            {
                if (result.Count >= maxConcepts || string.IsNullOrWhiteSpace(rawLabel)) return;
                string cleaned = rawLabel.Trim();
                if (cleaned.Length < 3 || cleaned.Length > 48) return;
                if (Stopwords.Contains(cleaned) || GenericHeadings.Contains(cleaned)) return;
                string cid = NormalizeConceptId(cleaned);
                if (cid.Length < 4 || !seen.Add(cid)) return;
                result.Add((cid, cleaned));
            }

            if (!string.IsNullOrWhiteSpace(sectionHeading))
            {
                string h = sectionHeading.Trim();
                if (!h.StartsWith("Diagram OCR", StringComparison.OrdinalIgnoreCase))
                {
                    TryAdd(h);
                }
            }

            if (string.IsNullOrWhiteSpace(chunkText)) return result;

            MatchCollection capMatches = CapitalizedPhraseRegex.Matches(chunkText);
            for (int i = 0; i < capMatches.Count && result.Count < maxConcepts; i++)
            {
                string m = capMatches[i].Value.Trim();
                if (m.Length >= 4 && !Stopwords.Contains(m))
                {
                    TryAdd(m);
                }
            }

            MatchCollection codeMatches = CodeOrSnakeRegex.Matches(chunkText);
            for (int i = 0; i < codeMatches.Count && result.Count < maxConcepts; i++)
            {
                TryAdd(codeMatches[i].Value);
            }

            if (result.Count < maxConcepts)
            {
                // Frequency-ranked fallback domain keywords
                var freq = new Dictionary<string, (int Count, string Sample)>(StringComparer.OrdinalIgnoreCase);
                MatchCollection kwMatches = KeywordRegex.Matches(chunkText);
                for (int i = 0; i < kwMatches.Count; i++)
                {
                    string w = kwMatches[i].Value;
                    if (w.Length < 5 || Stopwords.Contains(w)) continue;
                    if (freq.TryGetValue(w, out var entry))
                    {
                        freq[w] = (entry.Count + 1, entry.Sample);
                    }
                    else
                    {
                        freq[w] = (1, w);
                    }
                }
                var ranked = new List<(int Count, string Sample)>(freq.Values);
                ranked.Sort((a, b) =>
                {
                    int cmp = b.Count.CompareTo(a.Count);
                    return cmp != 0 ? cmp : string.Compare(a.Sample, b.Sample, StringComparison.OrdinalIgnoreCase);
                });
                for (int i = 0; i < ranked.Count && result.Count < maxConcepts; i++)
                {
                    TryAdd(ranked[i].Sample);
                }
            }

            return result;
        }

        public static StudyConceptGraphDto BuildGraph(RagKnowledgeStoreDto store, long nowUtcMs = 0L)
        {
            var graph = new StudyConceptGraphDto { version = 1, updatedAtUtcMs = nowUtcMs };
            if (store?.documents == null || store.documents.Count == 0) return graph;

            var fsrsByChunk = new Dictionary<string, FsrsCardStateDto>(StringComparer.OrdinalIgnoreCase);
            if (store.fsrsCards != null)
            {
                for (int i = 0; i < store.fsrsCards.Count; i++)
                {
                    FsrsCardStateDto card = store.fsrsCards[i];
                    if (card != null && !string.IsNullOrWhiteSpace(card.cardKey))
                    {
                        fsrsByChunk[card.cardKey] = card;
                    }
                }
            }

            var nodesById = new Dictionary<string, StudyConceptNodeDto>(StringComparer.Ordinal);
            var nodeDocs = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var nodeChunks = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var edgeWeights = new Dictionary<(string From, string To), (float Weight, string Relation)>();

            void AddEdge(string a, string b, float delta, string relation)
            {
                if (string.Equals(a, b, StringComparison.Ordinal)) return;
                string from = a;
                string to = b;
                if (relation == "related" && string.CompareOrdinal(from, to) > 0)
                {
                    from = b;
                    to = a;
                }
                var key = (from, to);
                if (edgeWeights.TryGetValue(key, out var prev))
                {
                    string mergedRel = prev.Relation == "prerequisite" || relation == "prerequisite" ? "prerequisite" : "related";
                    edgeWeights[key] = (Math.Min(50f, prev.Weight + delta), mergedRel);
                }
                else
                {
                    edgeWeights[key] = (delta, relation);
                }
            }

            for (int d = 0; d < store.documents.Count; d++)
            {
                RagDocumentRecordDto doc = store.documents[d];
                if (doc?.chunks == null || doc.chunks.Count == 0) continue;

                List<string> prevChunkConcepts = null;
                for (int c = 0; c < doc.chunks.Count; c++)
                {
                    RagChunkDto chunk = doc.chunks[c];
                    if (chunk == null || string.IsNullOrWhiteSpace(chunk.text)) continue;

                    List<(string ConceptId, string Label)> extracted = ExtractChunkConcepts(chunk.sectionHeading, chunk.text, maxConcepts: 6);
                    var currentIds = new List<string>(extracted.Count);

                    for (int k = 0; k < extracted.Count; k++)
                    {
                        string cid = extracted[k].ConceptId;
                        string label = extracted[k].Label;
                        currentIds.Add(cid);

                        if (!nodesById.TryGetValue(cid, out StudyConceptNodeDto node))
                        {
                            node = new StudyConceptNodeDto { conceptId = cid, label = label };
                            nodesById[cid] = node;
                            nodeDocs[cid] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            nodeChunks[cid] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        }
                        node.mentionCount++;
                        if (!string.IsNullOrWhiteSpace(doc.docId) && nodeDocs[cid].Add(doc.docId) && node.docIds.Count < 32)
                        {
                            node.docIds.Add(doc.docId);
                        }
                        if (!string.IsNullOrWhiteSpace(chunk.chunkId) && nodeChunks[cid].Add(chunk.chunkId) && node.chunkIds.Count < 64)
                        {
                            node.chunkIds.Add(chunk.chunkId);
                        }
                    }

                    // Co-occurrence edges inside the same chunk (+1.0)
                    for (int i = 0; i < currentIds.Count; i++)
                    {
                        for (int j = i + 1; j < currentIds.Count; j++)
                        {
                            AddEdge(currentIds[i], currentIds[j], 1.0f, "related");
                        }
                    }

                    // Adjacent chunk sequential prerequisite edges (+0.5)
                    if (prevChunkConcepts != null)
                    {
                        int pLim = Math.Min(prevChunkConcepts.Count, 3);
                        int cLim = Math.Min(currentIds.Count, 3);
                        for (int i = 0; i < pLim; i++)
                        {
                            for (int j = 0; j < cLim; j++)
                            {
                                AddEdge(prevChunkConcepts[i], currentIds[j], 0.5f, "prerequisite");
                            }
                        }
                    }
                    prevChunkConcepts = currentIds;
                }
            }

            // Compute FSRS-linked mastery per node
            var rankedNodes = new List<StudyConceptNodeDto>(nodesById.Values);
            for (int i = 0; i < rankedNodes.Count; i++)
            {
                StudyConceptNodeDto node = rankedNodes[i];
                if (node.chunkIds.Count == 0)
                {
                    node.mastery01 = 0.15f;
                    continue;
                }
                float sum = 0f;
                for (int c = 0; c < node.chunkIds.Count; c++)
                {
                    if (fsrsByChunk.TryGetValue(node.chunkIds[c], out FsrsCardStateDto card))
                    {
                        sum += StudyDenseVectorMath.ComputeConceptMastery01(card.reps, card.stabilityDays, card.lapses);
                    }
                    else
                    {
                        sum += 0.15f;
                    }
                }
                node.mastery01 = Math.Clamp(sum / node.chunkIds.Count, 0.05f, 1f);
            }

            // Keep top MaxConceptNodes by mentionCount desc, then ordinal conceptId
            rankedNodes.Sort((a, b) =>
            {
                int cmp = b.mentionCount.CompareTo(a.mentionCount);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.conceptId, b.conceptId);
            });
            if (rankedNodes.Count > StudyVaultCaps.MaxConceptNodes)
            {
                rankedNodes.RemoveRange(StudyVaultCaps.MaxConceptNodes, rankedNodes.Count - StudyVaultCaps.MaxConceptNodes);
            }

            var keptIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rankedNodes.Count; i++) keptIds.Add(rankedNodes[i].conceptId);
            graph.nodes = rankedNodes;

            var rankedEdges = new List<StudyConceptEdgeDto>(Math.Min(edgeWeights.Count, StudyVaultCaps.MaxConceptEdges));
            foreach (var kvp in edgeWeights)
            {
                if (!keptIds.Contains(kvp.Key.From) || !keptIds.Contains(kvp.Key.To)) continue;
                rankedEdges.Add(new StudyConceptEdgeDto
                {
                    fromId = kvp.Key.From,
                    toId = kvp.Key.To,
                    weight = kvp.Value.Weight,
                    relation = kvp.Value.Relation
                });
            }
            rankedEdges.Sort((a, b) =>
            {
                int cmp = b.weight.CompareTo(a.weight);
                if (cmp != 0) return cmp;
                int fCmp = string.CompareOrdinal(a.fromId, b.fromId);
                return fCmp != 0 ? fCmp : string.CompareOrdinal(a.toId, b.toId);
            });
            if (rankedEdges.Count > StudyVaultCaps.MaxConceptEdges)
            {
                rankedEdges.RemoveRange(StudyVaultCaps.MaxConceptEdges, rankedEdges.Count - StudyVaultCaps.MaxConceptEdges);
            }
            graph.edges = rankedEdges;
            return graph;
        }

        /// <summary>
        /// Computes 1-hop Concept Knowledge-Graph retrieval boosts (capped &lt;= 0.25) for chunks matching
        /// query concepts directly (+0.15) or via 1-hop related/prerequisite edges (+0.08 * min(1, w/2)).
        /// </summary>
        public static Dictionary<string, float> ComputeQueryGraphBoosts(StudyConceptGraphDto graph, string query)
        {
            var boosts = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            if (graph?.nodes == null || graph.nodes.Count == 0 || string.IsNullOrWhiteSpace(query)) return boosts;

            string qLower = query.ToLowerInvariant();
            var matchedNodeIds = new HashSet<string>(StringComparer.Ordinal);
            var nodesById = new Dictionary<string, StudyConceptNodeDto>(graph.nodes.Count, StringComparer.Ordinal);

            for (int i = 0; i < graph.nodes.Count; i++)
            {
                StudyConceptNodeDto node = graph.nodes[i];
                if (node == null || string.IsNullOrWhiteSpace(node.conceptId)) continue;
                nodesById[node.conceptId] = node;
                string lbl = (node.label ?? string.Empty).ToLowerInvariant();
                if (lbl.Length >= 3 && qLower.Contains(lbl))
                {
                    matchedNodeIds.Add(node.conceptId);
                    if (node.chunkIds != null)
                    {
                        for (int c = 0; c < node.chunkIds.Count; c++)
                        {
                            AddBoost(boosts, node.chunkIds[c], 0.15f);
                        }
                    }
                }
            }

            if (matchedNodeIds.Count == 0 || graph.edges == null) return boosts;

            // 1-hop expansion across related & prerequisite edges
            for (int i = 0; i < graph.edges.Count; i++)
            {
                StudyConceptEdgeDto edge = graph.edges[i];
                if (edge == null) continue;
                string neighborId = null;
                if (matchedNodeIds.Contains(edge.fromId) && !matchedNodeIds.Contains(edge.toId))
                {
                    neighborId = edge.toId;
                }
                else if (matchedNodeIds.Contains(edge.toId) && !matchedNodeIds.Contains(edge.fromId))
                {
                    neighborId = edge.fromId;
                }
                if (neighborId == null || !nodesById.TryGetValue(neighborId, out StudyConceptNodeDto neighbor)) continue;
                float hopBoost = 0.08f * Math.Clamp(edge.weight / 2f, 0.25f, 1f);
                if (neighbor.chunkIds != null)
                {
                    for (int c = 0; c < neighbor.chunkIds.Count; c++)
                    {
                        AddBoost(boosts, neighbor.chunkIds[c], hopBoost);
                    }
                }
            }
            return boosts;
        }

        public static List<StudyConceptNodeDto> GetWeakestConcepts(StudyConceptGraphDto graph, int topN = 8)
        {
            var list = new List<StudyConceptNodeDto>();
            if (graph?.nodes == null || topN <= 0) return list;
            for (int i = 0; i < graph.nodes.Count; i++)
            {
                if (graph.nodes[i] != null && graph.nodes[i].mentionCount > 0)
                {
                    list.Add(graph.nodes[i]);
                }
            }
            list.Sort((a, b) =>
            {
                int mCmp = a.mastery01.CompareTo(b.mastery01);
                if (mCmp != 0) return mCmp;
                int cCmp = b.mentionCount.CompareTo(a.mentionCount);
                return cCmp != 0 ? cCmp : string.CompareOrdinal(a.conceptId, b.conceptId);
            });
            if (list.Count > topN) list.RemoveRange(topN, list.Count - topN);
            return list;
        }

        private static void AddBoost(Dictionary<string, float> boosts, string chunkId, float delta)
        {
            if (string.IsNullOrWhiteSpace(chunkId)) return;
            boosts.TryGetValue(chunkId, out float existing);
            boosts[chunkId] = Math.Min(0.25f, existing + delta);
        }
    }
}
