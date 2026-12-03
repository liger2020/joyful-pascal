import struct
import json
import math
import os
import shutil

VRM_PATH = r"c:\Users\super\Documents\antigravity\joyful-pascal\android-companion-app\app\src\main\assets\models\shiba_miyuki.vrm"
BACKUP_PATH = r"C:\Users\super\.gemini\antigravity\scratch\teamwork\2b212027-a261-4d92-a02d-d45fb5ba4abf\.agents\teamwork\worker_m1\shiba_miyuki_orig.vrm"

print(f"1. Backing up original VRM to {BACKUP_PATH}...")
shutil.copy2(VRM_PATH, BACKUP_PATH)

print("2. Parsing original VRM container...")
with open(VRM_PATH, 'rb') as f:
    magic, ver, total_len = struct.unpack('<III', f.read(12))
    assert magic == 0x46546C67, "Invalid glTF magic"
    assert ver == 2, "Unsupported glTF version"
    
    json_len, json_type = struct.unpack('<II', f.read(8))
    assert json_type == 0x4E4F534A, "Invalid JSON chunk type"
    gltf_json_bytes = f.read(json_len)
    gltf = json.loads(gltf_json_bytes.decode('utf-8'))
    
    bin_len, bin_type = struct.unpack('<II', f.read(8))
    assert bin_type == 0x004E4942, "Invalid BIN chunk type"
    bin_data = bytearray(f.read(bin_len))

print(f"Original GLTF JSON len: {json_len}, BIN len: {bin_len}")

def get_positions(mesh_idx):
    mesh = gltf['meshes'][mesh_idx]
    prim = mesh['primitives'][0]
    pos_acc_idx = prim['attributes']['POSITION']
    acc = gltf['accessors'][pos_acc_idx]
    bv = gltf['bufferViews'][acc['bufferView']]
    offset = bv.get('byteOffset', 0) + acc.get('byteOffset', 0)
    stride = bv.get('byteStride', 12)
    count = acc['count']
    
    positions = []
    for i in range(count):
        pos_bytes = bin_data[offset + i * stride : offset + i * stride + 12]
        x, y, z = struct.unpack('<fff', pos_bytes)
        positions.append((x, y, z))
    return positions

def compute_morph_deltas(positions):
    """
    Computes (dx, dy, dz) for unit influence (1.0) of each of the 4 sliders:
    1. Body_Bust_Size
    2. Body_Waist_Slim
    3. Body_Hip_Width
    4. Body_Thigh_Full
    """
    bust_deltas = []
    waist_deltas = []
    hip_deltas = []
    thigh_deltas = []

    for (x0, y0, z0) in positions:
        # Check torso/leg exclusion condition
        is_torso_leg = not (y0 > 1.12 and abs(x0) > 0.19)

        # 1. Bust_Size (around Y = 1.19m, front Z > 0.015m, |x| < 0.15)
        if is_torso_leg and (1.08 <= y0 <= 1.30) and (z0 > 0.015) and (abs(x0) < 0.15):
            wy = math.exp(-0.5 * ((y0 - 1.195) / 0.048) ** 2)
            wx = math.exp(-0.5 * ((abs(x0) - 0.052) / 0.042) ** 2)
            w = wy * wx
            b_dz = 0.028 * w
            b_dx = x0 * (0.08 * w)
            b_dy = -0.003 * w
            bust_deltas.append((b_dx, b_dy, b_dz))
        else:
            bust_deltas.append((0.0, 0.0, 0.0))

        # 2. Waist_Slim (around Y = 1.04m, |x| < 0.18)
        if is_torso_leg and (0.94 <= y0 <= 1.15) and (abs(x0) < 0.18):
            wy = math.exp(-0.5 * ((y0 - 1.045) / 0.052) ** 2)
            w_dx = -0.18 * wy * x0
            w_dy = 0.0
            w_dz = -0.12 * wy * z0
            waist_deltas.append((w_dx, w_dy, w_dz))
        else:
            waist_deltas.append((0.0, 0.0, 0.0))

        # 3. Hip_Width (around Y = 0.88m, |x| < 0.35)
        if is_torso_leg and (0.70 <= y0 <= 1.02) and (abs(x0) < 0.35):
            wy = math.exp(-0.5 * ((y0 - 0.88) / 0.085) ** 2)
            h_dx = 0.16 * wy * x0
            h_dy = 0.0
            h_dz = 0.10 * wy * z0
            hip_deltas.append((h_dx, h_dy, h_dz))
        else:
            hip_deltas.append((0.0, 0.0, 0.0))

        # 4. Thigh_Full (around Y = 0.68m, |x| < 0.32)
        if is_torso_leg and (0.48 <= y0 <= 0.88) and (abs(x0) < 0.32):
            wy = math.exp(-0.5 * ((y0 - 0.68) / 0.095) ** 2)
            t_dx = 0.14 * wy * x0
            t_dy = 0.0
            t_dz = 0.14 * wy * z0
            thigh_deltas.append((t_dx, t_dy, t_dz))
        else:
            thigh_deltas.append((0.0, 0.0, 0.0))

    return [bust_deltas, waist_deltas, hip_deltas, thigh_deltas]

# Target meshes: Mesh 0 (Body.baked), Mesh 4 (Miyuki_Sheer), Mesh 5 (Miyuki_Uniform)
target_meshes = [0, 4, 5]
target_names = ["Body_Bust_Size", "Body_Waist_Slim", "Body_Hip_Width", "Body_Thigh_Full"]

# Track accessor indices for VRMC_vrm expressions mapping
# key: (mesh_idx, target_idx) -> accessor_idx
mesh_target_accessors = {}

print("3. Baking morph targets into glTF buffers...")
for mesh_idx in target_meshes:
    mesh = gltf['meshes'][mesh_idx]
    mesh_name = mesh['name']
    positions = get_positions(mesh_idx)
    deltas_list = compute_morph_deltas(positions)
    prim = mesh['primitives'][0]
    
    prim_targets = []
    
    for t_idx, deltas in enumerate(deltas_list):
        t_name = target_names[t_idx]
        count = len(deltas)
        
        # Calculate bounds
        min_x = min(d[0] for d in deltas)
        max_x = max(d[0] for d in deltas)
        min_y = min(d[1] for d in deltas)
        max_y = max(d[1] for d in deltas)
        min_z = min(d[2] for d in deltas)
        max_z = max(d[2] for d in deltas)
        
        # Ensure 4-byte alignment of bin_data
        while len(bin_data) % 4 != 0:
            bin_data.append(0)
            
        start_offset = len(bin_data)
        
        # Pack VEC3 float deltas
        packed_bytes = bytearray()
        for d in deltas:
            packed_bytes.extend(struct.pack('<fff', d[0], d[1], d[2]))
        
        bin_data.extend(packed_bytes)
        byte_len = len(packed_bytes)
        
        # Create bufferView
        bv_idx = len(gltf['bufferViews'])
        gltf['bufferViews'].append({
            'buffer': 0,
            'byteOffset': start_offset,
            'byteLength': byte_len,
            'target': 34962 # ARRAY_BUFFER
        })
        
        # Create accessor
        acc_idx = len(gltf['accessors'])
        gltf['accessors'].append({
            'bufferView': bv_idx,
            'componentType': 5126, # FLOAT
            'count': count,
            'type': 'VEC3',
            'min': [min_x, min_y, min_z],
            'max': [max_x, max_y, max_z]
        })
        
        prim_targets.append({'POSITION': acc_idx})
        mesh_target_accessors[(mesh_idx, t_idx)] = acc_idx
        
        non_zero = sum(1 for d in deltas if abs(d[0]) > 1e-6 or abs(d[1]) > 1e-6 or abs(d[2]) > 1e-6)
        print(f"  Mesh {mesh_idx} ({mesh_name}) Target '{t_name}': {non_zero}/{count} affected vertices, accessor {acc_idx}")

    prim['targets'] = prim_targets
    mesh['extras'] = mesh.get('extras', {})
    mesh['extras']['targetNames'] = target_names
    mesh['weights'] = [0.0, 0.0, 0.0, 0.0]

# Update buffer 0 byteLength
gltf['buffers'][0]['byteLength'] = len(bin_data)
print(f"Updated buffer 0 byteLength: {len(bin_data)}")

print("4. Updating VRMC_vrm expressions with 4 custom body sliders...")
# Mesh 0 is node 132, Mesh 4 is node 137, Mesh 5 is node 138
node_map = {0: 132, 4: 137, 5: 138}

vrm_ext = gltf['extensions']['VRMC_vrm']
custom_exprs = vrm_ext['expressions'].setdefault('custom', {})

for t_idx, t_name in enumerate(target_names):
    binds = []
    for m_idx in target_meshes:
        binds.append({
            'node': node_map[m_idx],
            'index': t_idx,
            'weight': 1.0
        })
    custom_exprs[t_name] = {
        'isBinary': False,
        'overrideBlink': 'none',
        'overrideLookAt': 'none',
        'overrideMouth': 'none',
        'morphTargetBinds': binds
    }
    print(f"  Added VRMC_vrm custom expression: {t_name} with {len(binds)} morphTargetBinds")

print("5. Configuring VRMC_springBone colliders and colliderGroups...")
sb = gltf['extensions']['VRMC_springBone']

# Add hip sphere collider on node 130 (J_Bip_C_Hips)
hip_collider_idx = len(sb['colliders'])
sb['colliders'].append({
    'node': 130, # J_Bip_C_Hips
    'shape': {
        'sphere': {
            'offset': [0.0, -0.015, 0.0],
            'radius': 0.125
        }
    }
})
print(f"  Added Collider {hip_collider_idx} on node 130 (J_Bip_C_Hips, radius=0.125m)")

# Add colliderGroup for hip
hip_cg_idx = len(sb['colliderGroups'])
sb['colliderGroups'].append({
    'name': 'CG_J_Bip_C_Hips',
    'colliders': [hip_collider_idx]
})
print(f"  Added ColliderGroup {hip_cg_idx} (CG_J_Bip_C_Hips)")

# Assign hip colliderGroup to all 6 skirt springs (Springs 9..14)
# Also tune stiffness, drag, and gravity across spring chains
skirt_spring_names = {'Skirt_FL', 'Skirt_FR', 'Skirt_SL', 'Skirt_SR', 'Skirt_BL', 'Skirt_BR'}
for s in sb['springs']:
    s_name = s.get('name', '')
    if s_name in skirt_spring_names:
        cg_list = s.get('colliderGroups', [])
        if hip_cg_idx not in cg_list:
            cg_list.insert(0, hip_cg_idx)
            s['colliderGroups'] = cg_list
        # Tune joints for optimal drape and zero body clipping
        for j in s.get('joints', []):
            j['hitRadius'] = 0.035
            j['stiffness'] = 0.74
            j['dragForce'] = 0.42
            j['gravityPower'] = 0.05
    elif 'HairBang' in s_name:
        for j in s.get('joints', []):
            j['hitRadius'] = 0.012
            j['stiffness'] = 0.85
            j['dragForce'] = 0.45
            j['gravityPower'] = 0.025
    elif 'HairSide' in s_name:
        for j in s.get('joints', []):
            j['hitRadius'] = 0.016
            j['stiffness'] = 0.68
            j['dragForce'] = 0.38
            j['gravityPower'] = 0.05
    elif 'HairBack' in s_name:
        for j in s.get('joints', []):
            j['hitRadius'] = 0.018
            j['stiffness'] = 0.62
            j['dragForce'] = 0.40
            j['gravityPower'] = 0.06
    elif 'UniformTie' in s_name:
        for j in s.get('joints', []):
            j['hitRadius'] = 0.016
            j['stiffness'] = 0.80
            j['dragForce'] = 0.45
            j['gravityPower'] = 0.04

print("6. Serializing updated GLB/VRM container...")
new_json_bytes = json.dumps(gltf, separators=(',', ':')).encode('utf-8')
while len(new_json_bytes) % 4 != 0:
    new_json_bytes += b' ' # glTF spec: JSON chunk padded with space (0x20)

while len(bin_data) % 4 != 0:
    bin_data.append(0) # glTF spec: BIN chunk padded with zero (0x00)

new_total_len = 12 + 8 + len(new_json_bytes) + 8 + len(bin_data)

with open(VRM_PATH, 'wb') as f:
    # 12-byte header
    f.write(struct.pack('<III', 0x46546C67, 2, new_total_len))
    # JSON chunk header & data
    f.write(struct.pack('<II', len(new_json_bytes), 0x4E4F534A))
    f.write(new_json_bytes)
    # BIN chunk header & data
    f.write(struct.pack('<II', len(bin_data), 0x004E4942))
    f.write(bin_data)

print(f"7. Successfully saved updated VRM to {VRM_PATH}")
print(f"   New file size: {new_total_len} bytes ({new_total_len / (1024*1024):.2f} MB)")
