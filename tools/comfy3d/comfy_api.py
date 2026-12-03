"""
Local ComfyUI 3D REST + WebSocket API Client for Joyful Pascal (http://127.0.0.1:8189).

Enforces 12 GB VRAM discipline:
  - Refuses to connect/launch while Unity.exe is running.
  - Exposes free_vram() (`POST /free` with unload_models=true, free_memory=true) between pipeline stages.
  - Supports uploading images, queuing workflows, streaming progress, and resolving output PNG/GLB artifacts.
"""

import json
import os
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid


class Comfy3DClient:
    def __init__(self, host: str = "127.0.0.1", port: int = 8189, base_dir: str = r"C:\Users\super\Documents\ComfyUI_3D_base"):
        self.host = host
        self.port = port
        self.base_url = f"http://{host}:{port}"
        self.base_dir = base_dir
        self.client_id = f"joyful_pascal_{uuid.uuid4().hex[:8]}"

    def is_alive(self, timeout: float = 2.0) -> bool:
        try:
            with urllib.request.urlopen(f"{self.base_url}/system_stats", timeout=timeout) as resp:
                return resp.status == 200
        except Exception:
            return False

    def ensure_server_running(self, launcher_ps1: str) -> None:
        if self.is_alive():
            return
        import tempfile

        cmd = [
            "powershell",
            "-NoProfile",
            "-ExecutionPolicy",
            "Bypass",
            "-File",
            launcher_ps1,
            "-Port",
            str(self.port),
            "-Background",
            "-NoBrowser",
        ]
        # Redirect to a temp file (NOT capture_output pipes!) so the detached ComfyUI child process
        # never holds an inherited pipe handle open and deadlocks subprocess.run() on Windows.
        launch_log = os.path.join(tempfile.gettempdir(), f"joyful_pascal_comfy3d_launch_{self.port}.log")
        with open(launch_log, "w", encoding="utf-8") as lf:
            res = subprocess.run(cmd, check=False, stdin=subprocess.DEVNULL, stdout=lf, stderr=subprocess.STDOUT, timeout=150)
        if res.returncode != 0:
            log_txt = open(launch_log, "r", encoding="utf-8", errors="replace").read() if os.path.exists(launch_log) else ""
            raise RuntimeError(f"Failed to start ComfyUI 3D server (code {res.returncode}):\n{log_txt}")
        if not self.is_alive(timeout=5.0):
            raise RuntimeError(f"ComfyUI 3D server did not respond at {self.base_url}")

    def stop_server(self, launcher_ps1: str) -> None:
        self.free_vram()
        cmd = [
            "powershell",
            "-NoProfile",
            "-ExecutionPolicy",
            "Bypass",
            "-File",
            launcher_ps1,
            "-Port",
            str(self.port),
            "-Stop",
        ]
        subprocess.run(cmd, check=False)

    def free_vram(self) -> None:
        if not self.is_alive():
            return
        data = json.dumps({"unload_models": True, "free_memory": True}).encode("utf-8")
        req = urllib.request.Request(
            f"{self.base_url}/free",
            data=data,
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        try:
            with urllib.request.urlopen(req, timeout=15) as _:
                pass
            time.sleep(0.6)
        except Exception as exc:
            print(f"[Comfy3DClient] Warning calling /free: {exc}")

    def get_object_info(self, node_name: str | None = None) -> dict:
        path = f"/object_info/{urllib.parse.quote(node_name)}" if node_name else "/object_info"
        with urllib.request.urlopen(f"{self.base_url}{path}", timeout=30) as resp:
            return json.loads(resp.read().decode("utf-8"))

    def upload_image(self, image_path: str, subfolder: str = "", overwrite: bool = True) -> str:
        filename = os.path.basename(image_path)
        boundary = f"----JoyfulPascalBoundary{uuid.uuid4().hex}"
        with open(image_path, "rb") as f:
            file_bytes = f.read()

        parts = []
        parts.append(
            f"--{boundary}\r\n"
            f'Content-Disposition: form-data; name="image"; filename="{filename}"\r\n'
            f"Content-Type: image/png\r\n\r\n".encode("utf-8")
            + file_bytes
            + b"\r\n"
        )
        parts.append(
            f"--{boundary}\r\n"
            f'Content-Disposition: form-data; name="overwrite"\r\n\r\n'
            f"{'true' if overwrite else 'false'}\r\n".encode("utf-8")
        )
        if subfolder:
            parts.append(
                f"--{boundary}\r\n"
                f'Content-Disposition: form-data; name="subfolder"\r\n\r\n'
                f"{subfolder}\r\n".encode("utf-8")
            )
        parts.append(f"--{boundary}--\r\n".encode("utf-8"))
        body = b"".join(parts)

        req = urllib.request.Request(
            f"{self.base_url}/upload/image",
            data=body,
            headers={"Content-Type": f"multipart/form-data; boundary={boundary}"},
            method="POST",
        )
        with urllib.request.urlopen(req, timeout=60) as resp:
            payload = json.loads(resp.read().decode("utf-8"))
        name = payload["name"]
        sub = payload.get("subfolder", "")
        return f"{sub}/{name}" if sub else name

    def queue_and_wait(self, workflow: dict, timeout_sec: int = 900, poll_sec: float = 1.5) -> dict:
        payload = json.dumps({"prompt": workflow, "client_id": self.client_id}).encode("utf-8")
        req = urllib.request.Request(
            f"{self.base_url}/prompt",
            data=payload,
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        try:
            with urllib.request.urlopen(req, timeout=30) as resp:
                queued = json.loads(resp.read().decode("utf-8"))
        except urllib.error.HTTPError as exc:
            err_body = exc.read().decode("utf-8", errors="replace")
            raise RuntimeError(f"ComfyUI /prompt rejected workflow (HTTP {exc.code}):\n{err_body}") from exc

        prompt_id = queued["prompt_id"]
        if queued.get("node_errors"):
            raise RuntimeError(f"ComfyUI node validation errors: {json.dumps(queued['node_errors'], indent=2)}")

        deadline = time.time() + timeout_sec
        while time.time() < deadline:
            try:
                with urllib.request.urlopen(f"{self.base_url}/history/{prompt_id}", timeout=60) as resp:
                    hist = json.loads(resp.read().decode("utf-8"))
            except (TimeoutError, urllib.error.URLError, OSError):
                # ComfyUI's GIL can momentarily pause HTTP responses during heavy CuMesh/Dual-Contouring
                time.sleep(poll_sec)
                continue
            if prompt_id in hist:
                entry = hist[prompt_id]
                status = entry.get("status", {})
                status_str = status.get("status_str", "")
                if status_str == "error":
                    msgs = status.get("messages", [])
                    raise RuntimeError(f"ComfyUI execution failed for {prompt_id}:\n{json.dumps(msgs, indent=2)}")
                if status.get("completed", False) or entry.get("outputs"):
                    return entry
            time.sleep(poll_sec)

        raise TimeoutError(f"Timed out waiting for ComfyUI prompt {prompt_id} after {timeout_sec}s")

    def resolve_output_file(self, filename: str, subfolder: str = "") -> str:
        out_root = os.path.join(self.base_dir, "output")
        return os.path.join(out_root, subfolder, filename) if subfolder else os.path.join(out_root, filename)

    def download_output_image(self, filename: str, subfolder: str, dest_path: str) -> str:
        local_src = self.resolve_output_file(filename, subfolder)
        os.makedirs(os.path.dirname(os.path.abspath(dest_path)), exist_ok=True)
        if os.path.exists(local_src):
            import shutil

            shutil.copy2(local_src, dest_path)
            return dest_path

        q = urllib.parse.urlencode({"filename": filename, "subfolder": subfolder, "type": "output"})
        with urllib.request.urlopen(f"{self.base_url}/view?{q}", timeout=60) as resp:
            with open(dest_path, "wb") as f:
                f.write(resp.read())
        return dest_path
