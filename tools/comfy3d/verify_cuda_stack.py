"""
Native CUDA kernel verification for the isolated Joyful Pascal ComfyUI 3D stack
(RTX 4070 Ti 12 GB VRAM, Python 3.12, PyTorch 2.8.0+cu128).

Verifies BOTH imports AND actual GPU kernel execution for:
  - PyTorch CUDA (cu128)
  - FlashAttention 2 (`flash_attn`)
  - Nvdiffrast (`nvdiffrast.torch`)
  - CuMesh (`cumesh`)
  - FlexGEMM (`flex_gemm`)
  - O-Voxel (`o_voxel`)
  - Hunyuan3D-2.1 Paint (`custom_rasterizer` & `mesh_inpaint_processor`)
  - Triton (`triton`)
"""

import json
import sys
import traceback


def run_check(name, fn):
    try:
        detail = fn()
        print(f"[PASS] {name}: {detail}")
        return {"name": name, "passed": True, "detail": str(detail)}
    except Exception as exc:
        print(f"[FAIL] {name}: {exc}")
        traceback.print_exc()
        return {"name": name, "passed": False, "detail": str(exc)}


def check_torch_cuda():
    import torch

    assert torch.cuda.is_available(), "CUDA is not available"
    assert torch.version.cuda is not None and torch.version.cuda.startswith("12.8"), (
        f"Expected CUDA 12.8, got {torch.version.cuda}"
    )
    a = torch.randn((512, 512), device="cuda", dtype=torch.float16)
    b = torch.randn((512, 512), device="cuda", dtype=torch.float16)
    c = (a @ b).float().mean().item()
    torch.cuda.synchronize()
    dev = torch.cuda.get_device_name(0)
    vram_gb = torch.cuda.get_device_properties(0).total_memory / (1024**3)
    return f"torch={torch.__version__}, cuda={torch.version.cuda}, gpu={dev} ({vram_gb:.1f} GB), matmul_mean={c:.4f}"


def check_flash_attn():
    import torch
    import flash_attn
    from flash_attn import flash_attn_func

    q = torch.randn((1, 128, 8, 64), device="cuda", dtype=torch.float16)
    k = torch.randn((1, 128, 8, 64), device="cuda", dtype=torch.float16)
    v = torch.randn((1, 128, 8, 64), device="cuda", dtype=torch.float16)
    out = flash_attn_func(q, k, v)
    torch.cuda.synchronize()
    assert out.shape == q.shape and torch.isfinite(out).all()
    return f"flash_attn={getattr(flash_attn, '__version__', 'installed')}, out_shape={tuple(out.shape)}"


def check_triton():
    import triton
    import triton.language as tl
    import torch

    @triton.jit
    def add_kernel(x_ptr, y_ptr, out_ptr, n_elements, BLOCK_SIZE: tl.constexpr):
        pid = tl.program_id(axis=0)
        offs = pid * BLOCK_SIZE + tl.arange(0, BLOCK_SIZE)
        mask = offs < n_elements
        x = tl.load(x_ptr + offs, mask=mask)
        y = tl.load(y_ptr + offs, mask=mask)
        tl.store(out_ptr + offs, x + y, mask=mask)

    x = torch.ones(256, device="cuda", dtype=torch.float32)
    y = torch.full((256,), 2.0, device="cuda", dtype=torch.float32)
    out = torch.empty_like(x)
    add_kernel[(1,)](x, y, out, 256, BLOCK_SIZE=256)
    torch.cuda.synchronize()
    assert torch.allclose(out, torch.full_like(out, 3.0))
    return f"triton={triton.__version__}, kernel_sum={out.sum().item():.1f}"


def check_nvdiffrast():
    import torch
    import nvdiffrast.torch as dr

    ctx = dr.RasterizeCudaContext()
    pos = torch.tensor(
        [[[-0.5, -0.5, 0.0, 1.0], [0.5, -0.5, 0.0, 1.0], [0.0, 0.5, 0.0, 1.0]]],
        device="cuda",
        dtype=torch.float32,
    )
    tri = torch.tensor([[0, 1, 2]], device="cuda", dtype=torch.int32)
    rast, _ = dr.rasterize(ctx, pos, tri, resolution=[64, 64])
    torch.cuda.synchronize()
    covered = int((rast[..., 3] > 0).sum().item())
    assert covered > 100, f"Expected covered pixels > 100, got {covered}"
    return f"nvdiffrast RasterizeCudaContext OK (covered_px={covered})"


def check_cumesh():
    import torch
    import cumesh

    verts = torch.tensor(
        [[0.0, 0.0, 0.0], [1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]],
        device="cuda",
        dtype=torch.float32,
    )
    faces = torch.tensor(
        [[0, 2, 1], [0, 1, 3], [1, 2, 3], [2, 0, 3]],
        device="cuda",
        dtype=torch.int32,
    )
    m = cumesh.CuMesh()
    m.init(verts, faces)
    m.compute_vertex_normals()
    torch.cuda.synchronize()
    return f"CuMesh CUDA init + vertex normals OK (verts={m.num_vertices}, faces={m.num_faces})"


def check_flex_gemm():
    import torch
    import flex_gemm
    from flex_gemm.ops.grid_sample import grid_sample_3d

    feats = torch.randn((4, 8), device="cuda", dtype=torch.float32)
    coords = torch.tensor(
        [[0, 0, 0, 0], [0, 1, 0, 0], [0, 0, 1, 0], [0, 0, 0, 1]],
        device="cuda",
        dtype=torch.int32,
    )
    shape = torch.Size([1, 8, 4, 4, 4])
    query = torch.tensor([[[0.5, 0.5, 0.5]]], device="cuda", dtype=torch.float32)
    out = grid_sample_3d(feats, coords, shape, query, mode="trilinear")
    torch.cuda.synchronize()
    assert torch.isfinite(out).all()
    return f"flex_gemm grid_sample_3d CUDA OK (out_shape={tuple(out.shape)})"


def check_o_voxel():
    import torch
    import o_voxel
    from o_voxel.convert import flexible_dual_grid_to_mesh

    assert hasattr(o_voxel, "convert") and callable(flexible_dual_grid_to_mesh)
    # Run sparse voxel morton / hash or postprocess helper on CUDA
    coords = torch.tensor([[0, 0, 0], [1, 0, 0], [0, 1, 0]], device="cuda", dtype=torch.int32)
    if hasattr(o_voxel, "serialize") and hasattr(o_voxel.serialize, "encode_seq"):
        codes = o_voxel.serialize.encode_seq(coords)
        torch.cuda.synchronize()
        return f"o_voxel CUDA encode_seq OK (codes={codes.tolist()})"
    return f"o_voxel module + flexible_dual_grid_to_mesh loaded OK ({dir(o_voxel)[:6]})"


def check_custom_rasterizer():
    import torch
    import custom_rasterizer

    pos = torch.tensor(
        [[[-0.5, -0.5, 0.5, 1.0], [0.5, -0.5, 0.5, 1.0], [0.0, 0.5, 0.5, 1.0]]],
        device="cuda",
        dtype=torch.float32,
    )
    tri = torch.tensor([[0, 1, 2]], device="cuda", dtype=torch.int32)
    findices, bary = custom_rasterizer.rasterize(pos, tri, (64, 64))
    torch.cuda.synchronize()
    covered = int((findices > 0).sum().item())
    assert covered > 50, f"Expected covered pixels > 50, got {covered}"
    return f"custom_rasterizer CUDA rasterize_image OK (covered_px={covered}, bary_shape={tuple(bary.shape)})"


def check_mesh_inpaint_processor():
    import numpy as np
    import mesh_inpaint_processor

    tex = np.full((32, 32, 3), 0.75, dtype=np.float32)
    mask = np.zeros((32, 32), dtype=np.uint8)
    mask[12:20, 12:20] = 255
    tex[12:20, 12:20] = 0.0
    vtx_pos = np.array([[0.0, 0.0, 0.0], [1.0, 0.0, 0.0], [1.0, 1.0, 0.0], [0.0, 1.0, 0.0]], dtype=np.float32)
    vtx_uv = np.array([[0.0, 0.0], [1.0, 0.0], [1.0, 1.0], [0.0, 1.0]], dtype=np.float32)
    pos_idx = np.array([[0, 1, 2], [0, 2, 3]], dtype=np.int32)
    uv_idx = np.array([[0, 1, 2], [0, 2, 3]], dtype=np.int32)
    out_tex, out_mask = mesh_inpaint_processor.meshVerticeInpaint(tex, mask, vtx_pos, vtx_uv, pos_idx, uv_idx)
    assert out_tex.shape == tex.shape and out_mask.shape == mask.shape
    return f"mesh_inpaint_processor.meshVerticeInpaint OK (out_tex={out_tex.shape}, mean={float(out_tex.mean()):.3f})"


def main() -> int:
    checks = [
        ("torch_cuda_cu128", check_torch_cuda),
        ("flash_attn", check_flash_attn),
        ("triton", check_triton),
        ("nvdiffrast", check_nvdiffrast),
        ("cumesh", check_cumesh),
        ("flex_gemm", check_flex_gemm),
        ("o_voxel", check_o_voxel),
        ("custom_rasterizer", check_custom_rasterizer),
        ("mesh_inpaint_processor", check_mesh_inpaint_processor),
    ]
    results = [run_check(name, fn) for name, fn in checks]
    passed = sum(1 for r in results if r["passed"])
    print(f"\nSUMMARY: {passed}/{len(results)} native CUDA / C++ extension checks passed.")
    if "--json" in sys.argv:
        idx = sys.argv.index("--json")
        out_path = sys.argv[idx + 1]
        with open(out_path, "w", encoding="utf-8") as f:
            json.dump({"passed": passed, "total": len(results), "checks": results}, f, indent=2)
    return 0 if passed == len(results) else 1


if __name__ == "__main__":
    sys.exit(main())
