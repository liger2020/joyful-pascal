/* Same-origin 3DGS back-to-front 16-bit counting-sort Web Worker (zero blob: URL, strict worker-src 'self'). */

const SORT_BUCKETS = 65536;
const counts = new Uint32Array(SORT_BUCKETS);
const offsets = new Uint32Array(SORT_BUCKETS);

let generation = 0;
let count = 0;
let srcPos = null;
let depths = null;
let buckets = null;

self.onmessage = function (e) {
  const msg = e.data;
  if (!msg || typeof msg.type !== 'string') return;

  if (msg.type === 'init') {
    generation = msg.generation | 0;
    count = msg.count | 0;
    srcPos = msg.positions instanceof Float32Array ? msg.positions : new Float32Array(msg.positions || 0);
    if (!depths || depths.length < count) {
      depths = new Float32Array(count);
      buckets = new Uint16Array(count);
    }
    return;
  }

  if (msg.type === 'sort') {
    if (!srcPos || count <= 1 || (msg.generation | 0) !== generation) {
      // BP-18: Always reply with a 'stale' ack (returning any transferred outBuffer) so main-thread
      // sortState.workerBusy never deadlocks permanently on generation mismatch.
      const recycled = msg.outBuffer instanceof Float32Array ? msg.outBuffer : null;
      if (recycled) {
        self.postMessage(
          { type: 'stale', generation: msg.generation | 0, indices: recycled },
          [recycled.buffer]
        );
      } else {
        self.postMessage({ type: 'stale', generation: msg.generation | 0 });
      }
      return;
    }

    const n = count;
    const cx = msg.cx;
    const cy = msg.cy;
    const cz = msg.cz;
    const dx = msg.dx;
    const dy = msg.dy;
    const dz = msg.dz;

    let minD = Infinity;
    let maxD = -Infinity;
    for (let i = 0; i < n; i++) {
      const o3 = i * 3;
      const d = (srcPos[o3] - cx) * dx + (srcPos[o3 + 1] - cy) * dy + (srcPos[o3 + 2] - cz) * dz;
      depths[i] = d;
      if (d < minD) minD = d;
      if (d > maxD) maxD = d;
    }

    const span = maxD - minD;
    const invSpan = span > 1e-6 ? ((SORT_BUCKETS - 1) / span) : 0;

    counts.fill(0);
    for (let i = 0; i < n; i++) {
      const b = (SORT_BUCKETS - 1) - Math.round((depths[i] - minD) * invSpan);
      const clampedB = b < 0 ? 0 : (b >= SORT_BUCKETS ? SORT_BUCKETS - 1 : b);
      buckets[i] = clampedB;
      counts[clampedB]++;
    }

    let running = 0;
    for (let b = 0; b < SORT_BUCKETS; b++) {
      offsets[b] = running;
      running += counts[b];
    }

    const out = msg.outBuffer instanceof Float32Array && msg.outBuffer.length >= n
      ? msg.outBuffer
      : new Float32Array(n);

    for (let i = 0; i < n; i++) {
      const b = buckets[i];
      const dest = offsets[b]++;
      out[dest] = i;
    }

    self.postMessage(
      {
        type: 'sorted',
        generation,
        count: n,
        indices: out,
      },
      [out.buffer]
    );
  }
};
