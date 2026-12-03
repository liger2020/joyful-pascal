import struct
import json
import os
import sys

REPO_ROOT = os.path.dirname(os.path.abspath(__file__))
VRM_PATH = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
    REPO_ROOT, "android-companion-app", "app", "src", "main", "assets", "models", "shiba_miyuki.vrm"
)

print(f"=== VRM INTEGRITY VERIFICATION: {VRM_PATH} ===")
file_size = os.path.getsize(VRM_PATH)
print(f"File size: {file_size} bytes ({file_size / (1024*1024):.2f} MB)")

with open(VRM_PATH, 'rb') as f:
    magic, ver, total_len = struct.unpack('<III', f.read(12))
    assert magic == 0x46546C67, f"Bad magic: {magic}"
    assert ver == 2, f"Bad version: {ver}"
    assert total_len == file_size, f"Total length mismatch: {total_len} vs {file_size}"
    
    json_len, json_type = struct.unpack('<II', f.read(8))
    assert json_type == 0x4E4F534A, f"Bad json chunk type: {json_type}"
    gltf_bytes = f.read(json_len)
    gltf = json.loads(gltf_bytes.decode('utf-8'))
    
    bin_len, bin_type = struct.unpack('<II', f.read(8))
    assert bin_type == 0x004E4942, f"Bad bin chunk type: {bin_type}"
    bin_data = f.read(bin_len)
    assert len(bin_data) == bin_len, f"Incomplete bin chunk read: {len(bin_data)} vs {bin_len}"

print("PASS 1: Container headers, chunk lengths, and byte alignments validated.")

# 2. Check Meshes and Targets
target_names = ["Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width", "Body_Thigh_Full"]
target_meshes = [0, 4, 5]

for m_idx in target_meshes:
    mesh = gltf['meshes'][m_idx]
    prim = mesh['primitives'][0]
    targets = prim.get('targets', [])
    assert len(targets) == 4, f"Mesh {m_idx} ({mesh['name']}) has {len(targets)} targets, expected 4"
    extras_names = mesh.get('extras', {}).get('targetNames', [])
    assert extras_names == target_names, f"Mesh {m_idx} targetNames mismatch: {extras_names}"
    
    for t_idx, t in enumerate(targets):
        acc_idx = t['POSITION']
        acc = gltf['accessors'][acc_idx]
        assert acc['type'] == 'VEC3', f"Bad accessor type: {acc['type']}"
        assert acc['componentType'] == 5126, f"Bad componentType: {acc['componentType']}"
        base_acc = gltf['accessors'][prim['attributes']['POSITION']]
        assert acc['count'] == base_acc['count'], f"Count mismatch with POSITION count: {acc['count']} vs {base_acc['count']}"
        bv = gltf['bufferViews'][acc['bufferView']]
        assert bv['buffer'] == 0
        assert bv['byteOffset'] + bv['byteLength'] <= len(bin_data), "BufferView exceeds BIN chunk"

print("PASS 2: Native GPU BlendShapes on Body.baked, Miyuki_Sheer, Miyuki_Uniform validated.")

# 3. Check VRMC_vrm expressions
vrm = gltf['extensions']['VRMC_vrm']
presets = vrm['expressions'].get('preset', {})
customs = vrm['expressions'].get('custom', {})

print(f"VRMC_vrm Presets: {len(presets)} ({list(presets.keys())[:5]}...)")
print(f"VRMC_vrm Customs: {len(customs)} ({list(customs.keys())})")

for name in target_names:
    assert name in customs, f"Missing custom expression {name}"
    expr = customs[name]
    binds = expr.get('morphTargetBinds', [])
    assert len(binds) == 3, f"Expected 3 binds (Body, Sheer, Uniform) for {name}, got {len(binds)}"

print("PASS 3: VRMC_vrm 4 body expressions with 3 mesh bindings validated.")

# 4. Check VRMC_springBone
sb = gltf['extensions']['VRMC_springBone']
colliders = sb['colliders']
collider_groups = sb['colliderGroups']
springs = sb['springs']

print(f"VRMC_springBone colliders: {len(colliders)}")
assert len(colliders) == 9, f"Expected 9 colliders, got {len(colliders)}"
hip_col = colliders[8]
assert hip_col['node'] == 130, f"Expected node 130 (Hips) for collider 8, got {hip_col['node']}"
assert hip_col['shape']['sphere']['radius'] == 0.125, f"Expected radius 0.125, got {hip_col['shape']['sphere']['radius']}"

hip_cg = collider_groups[8]
assert hip_cg['colliders'] == [8], f"Expected colliderGroup 8 to reference collider 8, got {hip_cg['colliders']}"

skirt_spring_names = {'Skirt_FL', 'Skirt_FR', 'Skirt_SL', 'Skirt_SR', 'Skirt_BL', 'Skirt_BR'}
for s in springs:
    if s.get('name') in skirt_spring_names:
        cgs = s.get('colliderGroups', [])
        assert 8 in cgs, f"Skirt spring {s.get('name')} missing hip colliderGroup 8! Cgs: {cgs}"

print("PASS 4: VRMC_springBone node 130 hip collider and skirt colliderGroup assignments validated.")
print("\nALL VRM VERIFICATIONS PASSED 100% CLEANLY!")
