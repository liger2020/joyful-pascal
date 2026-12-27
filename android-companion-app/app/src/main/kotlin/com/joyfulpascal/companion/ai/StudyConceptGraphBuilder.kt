package com.joyfulpascal.companion.ai

import com.joyfulpascal.companion.data.FsrsCardState
import com.joyfulpascal.companion.data.RagKnowledgeStore
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.nio.charset.StandardCharsets
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.min
import kotlin.math.sqrt
import kotlinx.serialization.Serializable

/**
 * Canonical Round 3 (#10 / U11) limits matching Desktop C# StudyVaultCaps and
 * tests/golden/u11_study_vault_kg_ocr_vectors.json 1:1.
 */
object StudyVaultCaps {
  const val MAX_DOCUMENTS = 1000
  const val MAX_TOTAL_CHUNKS = 25000
  const val MAX_SYNCED_FSRS_CARDS = 2000
  const val MAX_CHUNKS_PER_DOCUMENT = 256
  const val OFFLINE_VECTOR_DIM = 256
  const val MAX_EMBEDDING_VECTOR_DIM = 1536
  const val MAX_CONCEPT_NODES = 512
  const val MAX_CONCEPT_EDGES = 2048

  const val MAX_EXTRACTED_IMAGES_PER_PDF = 8
  const val MAX_IMAGE_STREAM_BYTES = 4 * 1024 * 1024
  const val MAX_IMAGE_DIMENSION_PX = 4096
  const val MAX_IMAGE_PIXELS = 4096L * 4096L
  const val MAX_TOTAL_IMAGE_BYTES_PER_PDF = 16L * 1024L * 1024L
}

data class QuantizedVector(
  val scale: Float,
  val values: ByteArray
)

data class ExtractedPdfDiagramImage(
  val imageIndex: Int,
  val width: Int,
  val height: Int,
  val mimeType: String,
  val filterKind: String,
  val imageBytes: ByteArray
)

@Serializable
data class StudyConceptNode(
  val conceptId: String = "",
  val label: String = "",
  val docIds: List<String> = emptyList(),
  val chunkIds: List<String> = emptyList(),
  val mentionCount: Int = 0,
  val mastery01: Float = 0.15f
)

@Serializable
data class StudyConceptEdge(
  val fromId: String = "",
  val toId: String = "",
  val weight: Float = 1f,
  val relation: String = "related"
)

@Serializable
data class StudyConceptGraph(
  val version: Int = 1,
  val updatedAtUtcMs: Long = 0L,
  val nodes: List<StudyConceptNode> = emptyList(),
  val edges: List<StudyConceptEdge> = emptyList()
)

data class StudyVaultStats(
  val documentCount: Int = 0,
  val maxDocuments: Int = StudyVaultCaps.MAX_DOCUMENTS,
  val totalChunkCount: Int = 0,
  val maxTotalChunks: Int = StudyVaultCaps.MAX_TOTAL_CHUNKS,
  val vectorChunkCount: Int = 0,
  val conceptNodeCount: Int = 0,
  val conceptEdgeCount: Int = 0,
  val ocrDiagramChunkCount: Int = 0,
  val vectorBackendLabel: String = "offline-hash-256",
  val isEncryptedSqliteVault: Boolean = false
)

/**
 * Deterministic 256-dim FNV-1a signed feature hashing, symmetric int8 quantization,
 * quantized cosine similarity, hybrid retrieval fusion, and concept mastery math
 * matching Desktop C# StudyDenseVectorMath and tests/golden/u11_study_vault_kg_ocr_vectors.json 1:1.
 */
object StudyDenseVectorMath {
  private const val FNV_OFFSET_BASIS: Long = 2166136261L
  private const val FNV_PRIME: Long = 16777619L
  private const val SHARD_MAGIC: Int = 0x56553131 // "VU11"
  private const val SHARD_VERSION: Int = 1

  fun computeFnv1a32(text: String): Long {
    if (text.isEmpty()) return FNV_OFFSET_BASIS
    val utf8 = text.toByteArray(StandardCharsets.UTF_8)
    var h = FNV_OFFSET_BASIS
    for (b in utf8) {
      h = ((h xor (b.toLong() and 0xFFL)) * FNV_PRIME) and 0xFFFFFFFFL
    }
    return h
  }

  fun roundHalfAwayFromZero(x: Float): Int {
    if (!x.isFinite()) return 0
    return if (x >= 0f) floor(x + 0.5).toInt() else ceil(x - 0.5).toInt()
  }

  fun projectOfflineDense256(text: String): FloatArray {
    val vec = FloatArray(StudyVaultCaps.OFFLINE_VECTOR_DIM)
    if (text.isBlank()) return vec
    val lower = text.lowercase()

    // 1. Word tokens ([a-z0-9_], len >= 2, max 128) weighted 2.0
    var wordCount = 0
    val wordBuf = StringBuilder(32)
    var i = 0
    while (i <= lower.length && wordCount < 128) {
      val ch = if (i < lower.length) lower[i] else ' '
      val isWord = (ch in 'a'..'z') || (ch in '0'..'9') || ch == '_'
      if (isWord) {
        wordBuf.append(ch)
      } else if (wordBuf.isNotEmpty()) {
        if (wordBuf.length >= 2) {
          val h = computeFnv1a32("w:$wordBuf")
          val idx = (h and 255L).toInt()
          val sign = if (((h ushr 8) and 1L) == 0L) 1f else -1f
          vec[idx] += sign * 2f
          wordCount++
        }
        wordBuf.setLength(0)
      }
      i++
    }

    // 2. Character 3-grams over normalized [a-z0-9] + single spaces (max 256) weighted 1.0
    val compactBuf = StringBuilder(min(lower.length, 1024))
    var prevSpace = true
    for (k in lower.indices) {
      if (compactBuf.length >= 1024) break
      val ch = lower[k]
      val isAlnum = (ch in 'a'..'z') || (ch in '0'..'9')
      if (isAlnum) {
        compactBuf.append(ch)
        prevSpace = false
      } else if (!prevSpace) {
        compactBuf.append(' ')
        prevSpace = true
      }
    }
    val compact = compactBuf.toString().trim()
    if (compact.length >= 3) {
      val triLimit = min(compact.length - 2, 256)
      for (t in 0 until triLimit) {
        val tri = compact.substring(t, t + 3)
        if (tri[0] == ' ' && tri[1] == ' ' && tri[2] == ' ') continue
        val h = computeFnv1a32("t:$tri")
        val idx = (h and 255L).toInt()
        val sign = if (((h ushr 8) and 1L) == 0L) 1f else -1f
        vec[idx] += sign * 1f
      }
    }

    var normSq = 0.0
    for (v in vec) normSq += v.toDouble() * v.toDouble()
    if (normSq > 1e-12) {
      val invNorm = (1.0 / sqrt(normSq)).toFloat()
      for (k in vec.indices) vec[k] *= invNorm
    }
    return vec
  }

  fun quantizeInt8(vector: FloatArray): QuantizedVector {
    if (vector.isEmpty()) return QuantizedVector(0f, ByteArray(0))
    var maxAbs = 0f
    for (raw in vector) {
      val v = if (raw.isFinite()) raw else 0f
      val av = abs(v)
      if (av > maxAbs) maxAbs = av
    }
    val q = ByteArray(vector.size)
    if (maxAbs <= 1e-8f) return QuantizedVector(0f, q)
    val scale = maxAbs / 127f
    val invScale = 1f / scale
    for (i in vector.indices) {
      val v = if (vector[i].isFinite()) vector[i] else 0f
      val rounded = roundHalfAwayFromZero(v * invScale).coerceIn(-127, 127)
      q[i] = rounded.toByte()
    }
    return QuantizedVector(scale, q)
  }

  fun computeCosineInt8(a: ByteArray, scaleA: Float, b: ByteArray, scaleB: Float): Float {
    if (a.isEmpty() || a.size != b.size || !scaleA.isFinite() || !scaleB.isFinite() || scaleA <= 0f || scaleB <= 0f) {
      return 0f
    }
    var dot = 0L
    var normA = 0L
    var normB = 0L
    for (i in a.indices) {
      val va = a[i].toInt()
      val vb = b[i].toInt()
      dot += va.toLong() * vb.toLong()
      normA += va.toLong() * va.toLong()
      normB += vb.toLong() * vb.toLong()
    }
    if (normA <= 0L || normB <= 0L) return 0f
    val denom = sqrt(normA.toDouble()) * sqrt(normB.toDouble())
    if (denom <= 1e-12) return 0f
    return (dot.toDouble() / denom).coerceIn(-1.0, 1.0).toFloat()
  }

  fun computeHybridScore(denseCosine: Float, bm25Score: Float, trigramSim: Float, graphBoost: Float): Float {
    val d = if (denseCosine.isFinite()) denseCosine.coerceIn(0f, 1f) else 0f
    val safeBm25 = if (bm25Score.isFinite()) bm25Score.coerceAtLeast(0f) else 0f
    val b = safeBm25 / (safeBm25 + 1.5f)
    val t = if (trigramSim.isFinite()) trigramSim.coerceIn(0f, 1f) else 0f
    val g = if (graphBoost.isFinite()) graphBoost.coerceIn(0f, 0.25f) else 0f
    return 0.45f * d + 0.35f * b + 0.20f * t + g
  }

  fun computeConceptMastery01(reps: Int, stabilityDays: Float, lapses: Int): Float {
    if (reps <= 0) return 0.15f
    val s = if (stabilityDays.isFinite()) stabilityDays.coerceAtLeast(0f) else 0f
    val baseVal = 0.25f + 0.75f * (s / (s + 14f))
    val penalty = lapses.coerceAtLeast(0) * 0.08f
    return (baseVal - penalty).coerceIn(0.05f, 1f)
  }

  fun serializeVectorBlob(q: QuantizedVector): ByteArray {
    val out = ByteArrayOutputStream(16 + q.values.size)
    DataOutputStream(out).use { dos ->
      dos.writeInt(SHARD_MAGIC)
      dos.writeInt(SHARD_VERSION)
      dos.writeInt(q.values.size)
      dos.writeFloat(if (q.scale.isFinite()) q.scale else 0f)
      dos.write(q.values)
    }
    return out.toByteArray()
  }

  fun deserializeVectorBlob(raw: ByteArray): QuantizedVector? {
    if (raw.size < 16) return null
    return runCatching {
      DataInputStream(ByteArrayInputStream(raw)).use { dis ->
        val magic = dis.readInt()
        val version = dis.readInt()
        val dim = dis.readInt()
        if (magic != SHARD_MAGIC || version != SHARD_VERSION || dim !in 1..StudyVaultCaps.MAX_EMBEDDING_VECTOR_DIM) {
          return null
        }
        val scale = dis.readFloat()
        val vec = ByteArray(dim)
        dis.readFully(vec)
        QuantizedVector(if (scale.isFinite()) scale else 0f, vec)
      }
    }.getOrNull()
  }
}

/**
 * Deterministic Concept Knowledge-Graph builder & 1-hop retrieval expander for Android U11,
 * matching Desktop C# StudyConceptGraphBuilder 1:1.
 */
object StudyConceptGraphBuilder {
  private val CAPITALIZED_PHRASE_REGEX = Regex("\\b[A-Z][a-zA-Z0-9]{2,}(?:\\s+[A-Z][a-zA-Z0-9]{2,}){0,2}\\b")
  private val CODE_OR_SNAKE_REGEX = Regex("\\b(?:[a-z]+(?:[A-Z][a-z0-9]+)+|[a-zA-Z][a-zA-Z0-9]*_[a-zA-Z0-9_]+)\\b")
  private val KEYWORD_REGEX = Regex("\\b[a-zA-Z][a-zA-Z0-9_-]{4,32}\\b")

  private val STOPWORDS = setOf(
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
  )

  private val GENERIC_HEADINGS = setOf(
    "document", "overview", "general", "notes", "summary", "introduction", "untitled", "page", "image ocr"
  )

  fun normalizeConceptId(label: String): String {
    if (label.isBlank()) return ""
    val sb = StringBuilder(40).append("c_")
    var prevUnderscore = true
    val trimmed = label.trim().lowercase()
    for (ch in trimmed) {
      if (sb.length >= 40) break
      if (ch in 'a'..'z' || ch in '0'..'9') {
        sb.append(ch)
        prevUnderscore = false
      } else if (!prevUnderscore) {
        sb.append('_')
        prevUnderscore = true
      }
    }
    val id = sb.toString().trimEnd('_')
    return if (id.length >= 4) id else ""
  }

  fun extractChunkConcepts(sectionHeading: String, chunkText: String, maxConcepts: Int = 6): List<Pair<String, String>> {
    val result = ArrayList<Pair<String, String>>(maxConcepts)
    val seen = HashSet<String>()

    fun tryAdd(rawLabel: String) {
      if (result.size >= maxConcepts || rawLabel.isBlank()) return
      val cleaned = rawLabel.trim()
      if (cleaned.length < 3 || cleaned.length > 48) return
      val lower = cleaned.lowercase()
      if (lower in STOPWORDS || lower in GENERIC_HEADINGS) return
      val cid = normalizeConceptId(cleaned)
      if (cid.length < 4 || !seen.add(cid)) return
      result.add(cid to cleaned)
    }

    if (sectionHeading.isNotBlank() && !sectionHeading.trim().startsWith("Diagram OCR", ignoreCase = true)) {
      tryAdd(sectionHeading)
    }
    if (chunkText.isBlank()) return result

    for (m in CAPITALIZED_PHRASE_REGEX.findAll(chunkText)) {
      if (result.size >= maxConcepts) break
      val v = m.value.trim()
      if (v.length >= 4 && v.lowercase() !in STOPWORDS) tryAdd(v)
    }
    for (m in CODE_OR_SNAKE_REGEX.findAll(chunkText)) {
      if (result.size >= maxConcepts) break
      tryAdd(m.value)
    }
    if (result.size < maxConcepts) {
      val freq = HashMap<String, Pair<Int, String>>()
      for (m in KEYWORD_REGEX.findAll(chunkText)) {
        val w = m.value
        val wl = w.lowercase()
        if (w.length < 5 || wl in STOPWORDS) continue
        val prev = freq[wl]
        freq[wl] = if (prev == null) 1 to w else (prev.first + 1) to prev.second
      }
      val ranked = freq.values.sortedWith(compareByDescending<Pair<Int, String>> { it.first }.thenBy { it.second.lowercase() })
      for (entry in ranked) {
        if (result.size >= maxConcepts) break
        tryAdd(entry.second)
      }
    }
    return result
  }

  fun buildGraph(store: RagKnowledgeStore, nowUtcMs: Long = 0L): StudyConceptGraph {
    if (store.documents.isEmpty()) return StudyConceptGraph(version = 1, updatedAtUtcMs = nowUtcMs)

    val fsrsByKey = HashMap<String, FsrsCardState>(store.fsrsCards.size)
    for (card in store.fsrsCards) {
      if (card.cardKey.isNotBlank()) fsrsByKey[card.cardKey.lowercase()] = card
    }

    class MutableNode(
      val conceptId: String,
      val label: String,
      val docIds: LinkedHashSet<String> = LinkedHashSet(),
      val chunkIds: LinkedHashSet<String> = LinkedHashSet(),
      var mentionCount: Int = 0
    )

    val nodesById = HashMap<String, MutableNode>()
    val edgeWeights = HashMap<Pair<String, String>, Pair<Float, String>>()

    fun addEdge(a: String, b: String, delta: Float, relation: String) {
      if (a == b) return
      var from = a
      var to = b
      if (relation == "related" && from > to) {
        from = b
        to = a
      }
      val key = from to to
      val prev = edgeWeights[key]
      if (prev != null) {
        val mergedRel = if (prev.second == "prerequisite" || relation == "prerequisite") "prerequisite" else "related"
        edgeWeights[key] = min(50f, prev.first + delta) to mergedRel
      } else {
        edgeWeights[key] = delta to relation
      }
    }

    for (doc in store.documents) {
      var prevChunkConcepts: List<String>? = null
      for (chunk in doc.chunks) {
        if (chunk.text.isBlank()) continue
        val extracted = extractChunkConcepts(chunk.sectionHeading, chunk.text, maxConcepts = 6)
        val currentIds = ArrayList<String>(extracted.size)
        for ((cid, label) in extracted) {
          currentIds.add(cid)
          val node = nodesById.getOrPut(cid) { MutableNode(cid, label) }
          node.mentionCount++
          if (doc.docId.isNotBlank() && node.docIds.size < 32) node.docIds.add(doc.docId)
          if (chunk.chunkId.isNotBlank() && node.chunkIds.size < 64) node.chunkIds.add(chunk.chunkId)
        }
        for (i in currentIds.indices) {
          for (j in i + 1 until currentIds.size) {
            addEdge(currentIds[i], currentIds[j], 1.0f, "related")
          }
        }
        if (prevChunkConcepts != null) {
          val pLim = min(prevChunkConcepts.size, 3)
          val cLim = min(currentIds.size, 3)
          for (i in 0 until pLim) {
            for (j in 0 until cLim) {
              addEdge(prevChunkConcepts[i], currentIds[j], 0.5f, "prerequisite")
            }
          }
        }
        prevChunkConcepts = currentIds
      }
    }

    val nodes = nodesById.values.map { n ->
      val mastery = if (n.chunkIds.isEmpty()) {
        0.15f
      } else {
        var sum = 0f
        for (cid in n.chunkIds) {
          val card = fsrsByKey[cid.lowercase()]
          sum += if (card != null) {
            StudyDenseVectorMath.computeConceptMastery01(card.reps, card.stabilityDays, card.lapses)
          } else {
            0.15f
          }
        }
        (sum / n.chunkIds.size).coerceIn(0.05f, 1f)
      }
      StudyConceptNode(
        conceptId = n.conceptId,
        label = n.label,
        docIds = n.docIds.toList(),
        chunkIds = n.chunkIds.toList(),
        mentionCount = n.mentionCount,
        mastery01 = mastery
      )
    }.sortedWith(compareByDescending<StudyConceptNode> { it.mentionCount }.thenBy { it.conceptId })
      .take(StudyVaultCaps.MAX_CONCEPT_NODES)

    val keptIds = nodes.mapTo(HashSet(nodes.size)) { it.conceptId }
    val edges = edgeWeights.entries
      .filter { it.key.first in keptIds && it.key.second in keptIds }
      .map { StudyConceptEdge(it.key.first, it.key.second, it.value.first, it.value.second) }
      .sortedWith(compareByDescending<StudyConceptEdge> { it.weight }.thenBy { it.fromId }.thenBy { it.toId })
      .take(StudyVaultCaps.MAX_CONCEPT_EDGES)

    return StudyConceptGraph(version = 1, updatedAtUtcMs = nowUtcMs, nodes = nodes, edges = edges)
  }

  fun computeQueryGraphBoosts(graph: StudyConceptGraph, query: String): Map<String, Float> {
    if (graph.nodes.isEmpty() || query.isBlank()) return emptyMap()
    val qLower = query.lowercase()
    val boosts = HashMap<String, Float>()
    val matchedNodeIds = HashSet<String>()
    val nodesById = HashMap<String, StudyConceptNode>(graph.nodes.size)

    fun addBoost(chunkId: String, delta: Float) {
      if (chunkId.isBlank()) return
      val k = chunkId.lowercase()
      boosts[k] = min(0.25f, (boosts[k] ?: 0f) + delta)
    }

    for (node in graph.nodes) {
      if (node.conceptId.isBlank()) continue
      nodesById[node.conceptId] = node
      val lbl = node.label.lowercase()
      if (lbl.length >= 3 && lbl in qLower) {
        matchedNodeIds.add(node.conceptId)
        for (cid in node.chunkIds) addBoost(cid, 0.15f)
      }
    }
    if (matchedNodeIds.isEmpty()) return boosts

    for (edge in graph.edges) {
      val neighborId = when {
        edge.fromId in matchedNodeIds && edge.toId !in matchedNodeIds -> edge.toId
        edge.toId in matchedNodeIds && edge.fromId !in matchedNodeIds -> edge.fromId
        else -> null
      } ?: continue
      val neighbor = nodesById[neighborId] ?: continue
      val hopBoost = 0.08f * (edge.weight / 2f).coerceIn(0.25f, 1f)
      for (cid in neighbor.chunkIds) addBoost(cid, hopBoost)
    }
    return boosts
  }

  fun getWeakestConcepts(graph: StudyConceptGraph, topN: Int = 8): List<StudyConceptNode> {
    if (topN <= 0 || graph.nodes.isEmpty()) return emptyList()
    return graph.nodes
      .filter { it.mentionCount > 0 }
      .sortedWith(compareBy<StudyConceptNode> { it.mastery01 }.thenByDescending { it.mentionCount }.thenBy { it.conceptId })
      .take(topN)
  }
}
