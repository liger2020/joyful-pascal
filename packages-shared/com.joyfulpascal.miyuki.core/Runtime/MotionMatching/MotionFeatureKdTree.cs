using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Pure C# zero-GC static KD-tree over 24-dim weighted motion-matching features.
    /// Splits recursively along the highest-variance dimension at the median (leaf size = 16)
    /// and executes iterative branch-and-bound nearest-neighbor search with continuation bias
    /// using preallocated traversal stacks (0 B per-query allocation, 0 MB GPU VRAM).
    /// </summary>
    public sealed class MotionFeatureKdTree
    {
        public const int LeafSize = 16;
        private const int MaxStackDepth = 64;

        private struct KdNode
        {
            public int SplitDim;      // -1 for leaf
            public float SplitValue;
            public int LeftChild;     // or leaf start offset into _orderedIndices
            public int RightChild;    // or leaf count
        }

        private readonly int _dim;
        private readonly float[] _weights;
        private float[] _weightedFeatures = Array.Empty<float>();
        private int[] _orderedIndices = Array.Empty<int>();
        private KdNode[] _nodes = Array.Empty<KdNode>();
        private int _frameCount;
        private int _nodeCount;

        // Preallocated zero-GC query scratch buffers
        private readonly float[] _weightedQuery;
        private readonly int[] _stackNode = new int[MaxStackDepth];
        private readonly float[] _stackMinDistSq = new float[MaxStackDepth];

        public int FrameCount => _frameCount;
        public int NodeCount => _nodeCount;
        public int EstimatedCpuBytes =>
            (_weightedFeatures.Length * sizeof(float)) +
            (_orderedIndices.Length * sizeof(int)) +
            (_nodes.Length * 16) +
            (_weights.Length * sizeof(float));

        public MotionFeatureKdTree(int featureDim = MotionMatchingConstants.FeatureDim, float[] featureWeights = null)
        {
            _dim = Math.Max(1, featureDim);
            _weights = new float[_dim];
            for (int d = 0; d < _dim; d++)
            {
                float w = (featureWeights != null && d < featureWeights.Length)
                    ? featureWeights[d]
                    : (d < MotionMatchingConstants.FeatureWeights.Length ? MotionMatchingConstants.FeatureWeights[d] : 1f);
                _weights[d] = (float.IsNaN(w) || float.IsInfinity(w) || w < 0f) ? 1f : w;
            }
            _weightedQuery = new float[_dim];
        }

        /// <summary>
        /// Builds the static KD-tree from a flat row-major raw feature array of length <c>frameCount * featureDim</c>.
        /// </summary>
        public void Build(float[] rawFeaturesFlat, int frameCount)
        {
            if (rawFeaturesFlat == null || frameCount <= 0 || rawFeaturesFlat.Length < frameCount * _dim)
            {
                _frameCount = 0;
                _nodeCount = 0;
                _weightedFeatures = Array.Empty<float>();
                _orderedIndices = Array.Empty<int>();
                _nodes = Array.Empty<KdNode>();
                return;
            }

            _frameCount = frameCount;
            _weightedFeatures = new float[frameCount * _dim];
            _orderedIndices = new int[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                _orderedIndices[i] = i;
                int row = i * _dim;
                for (int d = 0; d < _dim; d++)
                {
                    float v = rawFeaturesFlat[row + d];
                    if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
                    _weightedFeatures[row + d] = v * _weights[d];
                }
            }

            int maxNodes = Math.Max(1, (2 * frameCount) / Math.Max(1, LeafSize / 2) + 8);
            var nodeList = new List<KdNode>(maxNodes);
            BuildRecursive(nodeList, 0, frameCount);
            _nodes = nodeList.ToArray();
            _nodeCount = _nodes.Length;
        }

        /// <summary>
        /// Zero-GC branch-and-bound nearest-neighbor query. Returns the frame index minimizing
        /// Euclidean weighted feature distance, applying <paramref name="continuationBias"/>
        /// to <paramref name="preferredCurrentIndex"/> to eliminate frame thrashing.
        /// </summary>
        public int QueryNearest(
            float[] rawQuery,
            int preferredCurrentIndex,
            float continuationBias,
            out float bestCost,
            out int nodesVisited)
        {
            bestCost = float.PositiveInfinity;
            nodesVisited = 0;
            if (_frameCount <= 0 || _nodeCount <= 0 || rawQuery == null || rawQuery.Length < _dim)
            {
                return -1;
            }

            for (int d = 0; d < _dim; d++)
            {
                float q = rawQuery[d];
                if (float.IsNaN(q) || float.IsInfinity(q)) q = 0f;
                _weightedQuery[d] = q * _weights[d];
            }

            float safeBias = (float.IsNaN(continuationBias) || float.IsInfinity(continuationBias) || continuationBias < 0f)
                ? 0f
                : continuationBias;

            int bestIdx = -1;
            float bestDistSq = float.PositiveInfinity;

            // Evaluate preferred continuation frame first to tighten pruning radius immediately.
            // Because continuationBias subtracts from the Euclidean distance of preferredCurrentIndex,
            // any competing candidate must beat (preferredDist - safeBias) to win.
            if (preferredCurrentIndex >= 0 && preferredCurrentIndex < _frameCount)
            {
                float prefDist = Mathf.Sqrt(ComputeWeightedSqDist(preferredCurrentIndex));
                float biased = Mathf.Max(0f, prefDist - safeBias);
                bestIdx = preferredCurrentIndex;
                bestCost = biased;
                bestDistSq = biased * biased;
            }

            int sp = 0;
            _stackNode[sp] = 0;
            _stackMinDistSq[sp] = 0f;
            sp++;

            while (sp > 0)
            {
                sp--;
                int nodeIdx = _stackNode[sp];
                float lowerBoundSq = _stackMinDistSq[sp];
                if (lowerBoundSq > bestDistSq) continue;

                nodesVisited++;
                KdNode node = _nodes[nodeIdx];
                if (node.SplitDim < 0)
                {
                    int start = node.LeftChild;
                    int end = start + node.RightChild;
                    for (int k = start; k < end; k++)
                    {
                        int candidate = _orderedIndices[k];
                        if (candidate == preferredCurrentIndex) continue;
                        float dSq = ComputeWeightedSqDist(candidate);
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestIdx = candidate;
                        }
                    }
                    continue;
                }

                float diff = _weightedQuery[node.SplitDim] - node.SplitValue;
                float planeDistSq = diff * diff;
                float farLowerBoundSq = Mathf.Max(lowerBoundSq, planeDistSq);
                int nearChild = diff <= 0f ? node.LeftChild : node.RightChild;
                int farChild = diff <= 0f ? node.RightChild : node.LeftChild;

                // Reserve 1 slot for nearChild so nearChild is never silently dropped at MaxStackDepth - 1
                if (farLowerBoundSq <= bestDistSq && sp + 1 < MaxStackDepth)
                {
                    _stackNode[sp] = farChild;
                    _stackMinDistSq[sp] = farLowerBoundSq;
                    sp++;
                }
                if (sp < MaxStackDepth)
                {
                    _stackNode[sp] = nearChild;
                    _stackMinDistSq[sp] = lowerBoundSq;
                    sp++;
                }
            }

            if (bestIdx >= 0)
            {
                bestCost = Mathf.Sqrt(Mathf.Max(0f, bestDistSq));
            }
            return bestIdx;
        }

        /// <summary>
        /// Exact linear brute-force reference query used by unit tests to prove 0-mismatch KD-tree optimality.
        /// </summary>
        public int QueryBruteForce(float[] rawQuery, int preferredCurrentIndex, float continuationBias, out float bestCost)
        {
            bestCost = float.PositiveInfinity;
            if (_frameCount <= 0 || rawQuery == null || rawQuery.Length < _dim) return -1;

            for (int d = 0; d < _dim; d++)
            {
                float q = rawQuery[d];
                if (float.IsNaN(q) || float.IsInfinity(q)) q = 0f;
                _weightedQuery[d] = q * _weights[d];
            }

            float safeBias = (float.IsNaN(continuationBias) || float.IsInfinity(continuationBias) || continuationBias < 0f)
                ? 0f
                : continuationBias;

            int bestIdx = -1;
            for (int i = 0; i < _frameCount; i++)
            {
                float cost = Mathf.Sqrt(ComputeWeightedSqDist(i));
                if (i == preferredCurrentIndex) cost = Mathf.Max(0f, cost - safeBias);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private float ComputeWeightedSqDist(int frameIdx)
        {
            int row = frameIdx * _dim;
            float sum = 0f;
            for (int d = 0; d < _dim; d++)
            {
                float delta = _weightedFeatures[row + d] - _weightedQuery[d];
                sum += delta * delta;
            }
            return sum;
        }

        private int BuildRecursive(List<KdNode> nodes, int start, int count)
        {
            int myIndex = nodes.Count;
            nodes.Add(default);

            if (count <= LeafSize)
            {
                nodes[myIndex] = new KdNode
                {
                    SplitDim = -1,
                    SplitValue = 0f,
                    LeftChild = start,
                    RightChild = count
                };
                return myIndex;
            }

            int bestDim = 0;
            float bestSpread = -1f;
            for (int d = 0; d < _dim; d++)
            {
                float minV = float.PositiveInfinity;
                float maxV = float.NegativeInfinity;
                for (int i = start; i < start + count; i++)
                {
                    float v = _weightedFeatures[_orderedIndices[i] * _dim + d];
                    if (v < minV) minV = v;
                    if (v > maxV) maxV = v;
                }
                float spread = maxV - minV;
                if (spread > bestSpread)
                {
                    bestSpread = spread;
                    bestDim = d;
                }
            }

            if (bestSpread <= 1e-6f)
            {
                nodes[myIndex] = new KdNode
                {
                    SplitDim = -1,
                    SplitValue = 0f,
                    LeftChild = start,
                    RightChild = count
                };
                return myIndex;
            }

            int mid = start + (count / 2);
            Array.Sort(_orderedIndices, start, count, new DimIndexComparer(_weightedFeatures, _dim, bestDim));
            float splitVal = _weightedFeatures[_orderedIndices[mid] * _dim + bestDim];

            int left = BuildRecursive(nodes, start, mid - start);
            int right = BuildRecursive(nodes, mid, start + count - mid);
            nodes[myIndex] = new KdNode
            {
                SplitDim = bestDim,
                SplitValue = splitVal,
                LeftChild = left,
                RightChild = right
            };
            return myIndex;
        }

        private readonly struct DimIndexComparer : IComparer<int>
        {
            private readonly float[] _features;
            private readonly int _dim;
            private readonly int _splitDim;

            public DimIndexComparer(float[] features, int dim, int splitDim)
            {
                _features = features;
                _dim = dim;
                _splitDim = splitDim;
            }

            public int Compare(int a, int b)
            {
                float va = _features[a * _dim + _splitDim];
                float vb = _features[b * _dim + _splitDim];
                return va.CompareTo(vb);
            }
        }
    }
}
