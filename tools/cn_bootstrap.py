#!/usr/bin/env python3
r"""CN (WeGame/ACE) bootstrap for POE2Radar.

Loads the MiniDrv kernel memory helper, then launches the overlay with --cn.
On exit it removes only the services this script created.

Why this exists:
  The ACE-protected CN client denies PROCESS_VM_READ to normal user-mode tools.
  The overlay's ProcessHandle falls back to the already-loaded `\\.\MiniDrv`
  device; this script prepares that device on a fresh boot.

Validated on:
  Windows 10 Pro 19045 x64, PathOfExile_x64 1.0.0.130 (WeGame / CN).

Requires:
  - Administrator.
  - Python 3 (stdlib + optional capstone for dynamic ci.dll parsing).
  - tools/cn_driver/{ThrottleStop_signed.sys,minidrv.sys}

The DSE bypass is deliberately minimal: g_CiOptions 0x6 -> 0 only while
MiniDrv is loaded, then restored immediately. No RTCore64 is involved.
"""
from __future__ import annotations

import ctypes
import ctypes.wintypes as wt
import os
import struct
import subprocess
import sys
import time
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8", errors="replace")

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
TS_SERVICE = "TSDrv3"
TS_DEVICE = r"\\.\TSDrv3"
MINI_SERVICE = "MiniDrv"
MINI_DEVICE = r"\\.\MiniDrv"
TS_DRIVER = HERE / "cn_driver" / "ThrottleStop_signed.sys"
MINI_DRIVER = HERE / "cn_driver" / "minidrv.sys"

SPF_CLASS = 79
SPF_MAGIC = 0x6B756843
SPF_VERSION = 45
INFO_PFN = 6
INFO_RANGES = 17
SZ_MEMINFO = 0xB0
HDR_SIZE = 0x10 + SZ_MEMINFO
SZ_MMPFN = 24

PAGE = 0x1000
INVALID_HANDLE = ctypes.c_void_p(-1).value
GEN_READ_WRITE = 0xC0000000
OPEN_EXISTING = 3
FILE_SHARE_RW = 3

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
ntdll = ctypes.WinDLL("ntdll", use_last_error=True)
k32.CreateFileW.restype = wt.HANDLE
k32.CreateFileW.argtypes = [wt.LPCWSTR, wt.DWORD, wt.DWORD, wt.LPVOID, wt.DWORD, wt.DWORD, wt.HANDLE]
k32.DeviceIoControl.restype = wt.BOOL
k32.DeviceIoControl.argtypes = [wt.HANDLE, wt.DWORD, wt.LPVOID, wt.DWORD, wt.LPVOID, wt.DWORD,
                                ctypes.POINTER(wt.DWORD), wt.LPVOID]
k32.CloseHandle.argtypes = [wt.HANDLE]
k32.DeviceIoControl.argtypes = [wt.HANDLE, wt.DWORD, wt.LPVOID, wt.DWORD, wt.LPVOID, wt.DWORD,
                                ctypes.POINTER(wt.DWORD), wt.LPVOID]
ntdll.NtQuerySystemInformation.restype = ctypes.c_long
ntdll.NtQuerySystemInformation.argtypes = [ctypes.c_ulong, ctypes.c_void_p, ctypes.c_ulong,
                                           ctypes.POINTER(ctypes.c_ulong)]
ntdll.RtlAdjustPrivilege.restype = ctypes.c_long
ntdll.RtlAdjustPrivilege.argtypes = [ctypes.c_ulong, ctypes.c_ubyte, ctypes.c_ubyte,
                                      ctypes.POINTER(ctypes.c_ubyte)]


class SPF_INFO(ctypes.Structure):
    _fields_ = [("Version", wt.ULONG), ("Magic", wt.ULONG), ("InfoClass", wt.ULONG),
                ("Data", ctypes.c_void_p), ("Length", wt.ULONG)]


def is_admin() -> bool:
    try:
        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return False


def enable_privs() -> bool:
    ok = True
    for luid in (13, 20):  # SeSystemProfilePrivilege, SeDebugPrivilege
        prev = ctypes.c_ubyte(0)
        if ntdll.RtlAdjustPrivilege(luid, 1, 0, ctypes.byref(prev)) != 0:
            ok = False
    return ok


def open_device(path: str):
    h = k32.CreateFileW(path, GEN_READ_WRITE, FILE_SHARE_RW, None, OPEN_EXISTING, 0, None)
    if h in (0, INVALID_HANDLE, None):
        return None
    return h


def close_handle(h):
    if h not in (0, INVALID_HANDLE, None):
        k32.CloseHandle(h)


def sc(*args: str):
    r = subprocess.run(["sc.exe", *args], capture_output=True, text=True,
                       encoding="latin1", errors="replace")
    text = (r.stdout or "") + (r.stderr or "")
    low = text.lower()
    success = ("success" in low) or ("成功" in text) or (r.returncode == 0)
    return r.returncode, text.strip(), success


def _sc_start_with_retries(service: str, device: str, attempts: int = 3, delay: float = 0.5):
    for _ in range(attempts):
        rc, text, ok = sc("start", service)
        time.sleep(delay)
        h = open_device(device)
        if h is not None:
            return h, True
    return None, False


def ensure_service(service: str, device: str, driver: Path, label: str):
    """Return (device_handle, created_by_us). Reuses an existing running service."""
    h = open_device(device)
    if h is not None:
        return h, False
    if not driver.is_file():
        raise FileNotFoundError(f"{label} 驱动不存在: {driver}")

    # Try starting an existing service first (it may point at the same driver).
    rc, text, _ = sc("start", service)
    h, ok = _sc_start_with_retries(service, device, attempts=1, delay=0.5)
    if ok and h is not None:
        print(f"[bootstrap] 已启动已有服务 {service}", flush=True)
        return h, False

    # Clean legacy/stale service and create a fresh one.
    sc("stop", service)
    sc("delete", service)
    time.sleep(1.0)
    last = ""
    for attempt in range(1, 5):
        rc, text, ok = sc("create", service, "type=", "kernel", "start=", "demand",
                          "binPath=", "\\??\\" + str(driver.resolve()))
        last = text
        if ok:
            break
        time.sleep(1.0)
    if not ok:
        raise RuntimeError(f"无法创建服务 {service}: {last}")
    time.sleep(0.5)
    h, ok = _sc_start_with_retries(service, device, attempts=4, delay=0.7)
    if not ok:
        rc, text, _ = sc("query", service)
        raise RuntimeError(f"服务 {service} 未能启动，设备 {device} 打不开: {text}")
    print(f"[bootstrap] 已加载 {label}（服务 {service}）", flush=True)
    return h, True


def remove_service(service: str):
    sc("stop", service)
    sc("delete", service)


# ────────────────────────────── ThrottleStop physical I/O ──────────────────────────────

def ts_read(h, pa: int, n: int) -> bytes:
    ib = ctypes.create_string_buffer(struct.pack("<Q", pa), 8)
    ob = ctypes.create_string_buffer(n)
    ret = wt.DWORD(0)
    if not k32.DeviceIoControl(h, 0x80006498, ib, 8, ob, n, ctypes.byref(ret), None):
        raise OSError(f"TS read {pa:#x}/{n} err={ctypes.get_last_error()}")
    return ob.raw[:n]


def ts_write4(h, pa: int, value: int):
    # InputBufferLength = 8(address) + 4(data); driver writes data from +8.
    req = (struct.pack("<Q", pa) + struct.pack("<I", value)).ljust(16, b"\x00")
    ib = ctypes.create_string_buffer(req, 16)
    ret = wt.DWORD(0)
    ok = k32.DeviceIoControl(h, 0x8000649C, ib, 12, None, 0, ctypes.byref(ret), None)
    if not ok:
        raise OSError(f"TS write {pa:#x}={value:#x} err={ctypes.get_last_error()}")


# ────────────────────────────── Superfetch PFN mapping ──────────────────────────────

def spf(ic: int, buf, length: int):
    si = SPF_INFO(SPF_VERSION, SPF_MAGIC, ic, ctypes.cast(buf, ctypes.c_void_p), length)
    ret = ctypes.c_ulong(0)
    st = ntdll.NtQuerySystemInformation(SPF_CLASS, ctypes.byref(si), ctypes.sizeof(si), ctypes.byref(ret))
    return st, ret.value


def get_ram_ranges():
    buf = ctypes.create_string_buffer(0x4000)
    struct.pack_into("<I", buf, 0, 2)
    st, n = spf(INFO_RANGES, buf, 0x4000)
    if st != 0:
        return []
    raw = buf.raw[:n]
    cnt = struct.unpack_from("<I", raw, 8)[0]
    out = []
    for i in range(cnt):
        base_pfn, pages = struct.unpack_from("<QQ", raw, 0x10 + i * 16)
        if pages:
            out.append((base_pfn * PAGE, (base_pfn + pages) * PAGE))
    return out


def query_pfns(pfns):
    n = len(pfns)
    size = HDR_SIZE + n * SZ_MMPFN
    buf = ctypes.create_string_buffer(size)
    struct.pack_into("<II", buf, 0, 1, 0)
    struct.pack_into("<Q", buf, 8, n)
    for i, p in enumerate(pfns):
        struct.pack_into("<Q", buf, HDR_SIZE + i * SZ_MMPFN + 8, p)
    st, _ = spf(INFO_PFN, buf, size)
    if st != 0:
        return st, []
    raw = buf.raw
    out = []
    for i in range(n):
        o = HDR_SIZE + i * SZ_MMPFN
        u1 = struct.unpack_from("<Q", raw, o)[0]
        idx = struct.unpack_from("<Q", raw, o + 8)[0]
        u2 = struct.unpack_from("<Q", raw, o + 16)[0]
        same_owner = ((u1 >> 9) & ((1 << 48) - 1)) << 12
        out.append((idx, u2, same_owner))
    return 0, out


def build_kernel_va_index():
    idx = {}
    for start, end in get_ram_ranges():
        bp = start // PAGE
        pages = (end - start) // PAGE
        off = 0
        while off < pages:
            n = min(512, pages - off)
            st, res = query_pfns(range(bp + off, bp + off + n))
            if st == 0:
                for pfn, va, _ in res:
                    if va and (va >> 48) == 0xFFFF:
                        idx[va & ~0xFFF] = pfn * PAGE
            off += n
    return idx


# ────────────────────────────── ci.dll / g_CiOptions ──────────────────────────────

def get_module_base(name: str):
    size = ctypes.c_ulong(0)
    ntdll.NtQuerySystemInformation(11, None, 0, ctypes.byref(size))
    n = max(size.value, 0x1000)
    buf = ctypes.create_string_buffer(n)
    st = ntdll.NtQuerySystemInformation(11, buf, n, ctypes.byref(size))
    if (st & 0xFFFFFFFF) != 0:
        return None
    raw = buf.raw
    count = struct.unpack_from("<I", raw, 0)[0]
    for i in range(count):
        o = 8 + i * 0x128
        base = struct.unpack_from("<Q", raw, o + 0x10)[0]
        sz = struct.unpack_from("<I", raw, o + 0x18)[0]
        path = raw[o + 0x28:o + 0x28 + 256].split(b"\0")[0].decode("latin1", "replace")
        if os.path.basename(path).lower() == name.lower():
            return base, sz, path
    return None


def _pe_info(d):
    e = struct.unpack_from("<I", d, 0x3C)[0]
    nsec = struct.unpack_from("<H", d, e + 6)[0]
    optsz = struct.unpack_from("<H", d, e + 20)[0]
    magic = struct.unpack_from("<H", d, e + 24)[0]
    dd_off = e + 24 + (112 if magic == 0x20B else 96)
    sec_off = e + 24 + optsz
    secs = []
    for i in range(nsec):
        o = sec_off + i * 40
        vs, va, rs, rp = struct.unpack_from("<IIII", d, o + 8)
        secs.append((va, max(vs, rs), rp, rs))
    return dd_off, secs


def _rva_to_off(secs, rva, n=1):
    for va, sz, rp, rs in secs:
        if va <= rva and rva + n <= va + sz:
            return rp + (rva - va)
    return None


def _export_rva(d, secs, dd_off, name):
    exp_rva, _ = struct.unpack_from("<II", d, dd_off)
    off = _rva_to_off(secs, exp_rva)
    if off is None:
        return None
    nn = struct.unpack_from("<I", d, off + 0x18)[0]
    fo = _rva_to_off(secs, struct.unpack_from("<I", d, off + 0x1C)[0])
    no = _rva_to_off(secs, struct.unpack_from("<I", d, off + 0x20)[0])
    oo = _rva_to_off(secs, struct.unpack_from("<I", d, off + 0x24)[0])
    for i in range(nn):
        nrva = struct.unpack_from("<I", d, no + i * 4)[0]
        noff = _rva_to_off(secs, nrva)
        nm = d[noff:d.find(b"\0", noff)].decode("latin1", "replace")
        if nm == name:
            ov = struct.unpack_from("<H", d, oo + i * 2)[0]
            return struct.unpack_from("<I", d, fo + ov * 4)[0]
    return None


def find_gcioptions_rva():
    """Resolve ci.dll!g_CiOptions RVA. Falls back to the known 19045 RVA if capstone is absent."""
    ci_path = Path(os.environ.get("SystemRoot", r"C:\Windows")) / "System32" / "ci.dll"
    try:
        d = ci_path.read_bytes()
        dd_off, secs = _pe_info(d)
        ci_rva = _export_rva(d, secs, dd_off, "CiInitialize")
        if ci_rva is not None:
            from capstone import Cs, CS_ARCH_X86, CS_MODE_64
            from capstone.x86 import X86_OP_MEM, X86_OP_REG, X86_REG_RIP

            off = _rva_to_off(secs, ci_rva, 0x200)
            code = d[off:off + 0x200]
            call_rva = None
            for p in range(0, 0x100 - 20):
                if code[p:p + 3] != bytes.fromhex("4c8bcb"):
                    continue
                q = p + 3
                if code[q:q + 3] not in (bytes.fromhex("4c8bc7"), bytes.fromhex("448bc7")):
                    continue
                q += 3
                if code[q:q + 3] == bytes.fromhex("488bd6"):
                    q += 3
                elif code[q:q + 4] == bytes.fromhex("48894424"):
                    q += 5
                    if code[q:q + 3] != bytes.fromhex("488bd6"):
                        continue
                    q += 3
                elif code[q:q + 4] == bytes.fromhex("48898424"):
                    q += 8
                    if code[q:q + 3] != bytes.fromhex("488bd6"):
                        continue
                    q += 3
                else:
                    continue
                if code[q:q + 2] != bytes.fromhex("8bcd") or code[q + 2] != 0xE8:
                    continue
                rel = struct.unpack_from("<i", code, q + 3)[0]
                # q points at `mov ecx, ebp` (2 bytes); the call starts at q+2.
                call_rva = ci_rva + q + 2 + 5 + rel
                break
            if call_rva is not None:
                off2 = _rva_to_off(secs, call_rva, 0x100)
                code2 = d[off2:off2 + 0x100]
                md = Cs(CS_ARCH_X86, CS_MODE_64)
                md.detail = True
                for ins in md.disasm(code2, call_rva):
                    ops = ins.operands
                    if (ins.mnemonic == "mov" and len(ops) == 2 and
                            ops[0].type == X86_OP_MEM and ops[1].type == X86_OP_REG and
                            ops[1].size == 4 and ops[0].mem.base == X86_REG_RIP):
                        return ins.address + ins.size + ops[0].mem.disp
    except Exception as e:
        print(f"[bootstrap] ci.dll 动态解析不可用: {e}", flush=True)

    # Windows 10 19045 x64 validated value. The physical read below must still
    # confirm that the page at this RVA contains 0x6 before it is touched.
    return 0x391D0


def main() -> int:
    import argparse

    ap = argparse.ArgumentParser(description="Load MiniDrv and launch POE2Radar on the CN client")
    ap.add_argument("--overlay", type=Path, default=None, help="POE2Radar.Overlay.exe path")
    ap.add_argument("--load-only", action="store_true", help="load MiniDrv, do not launch the overlay")
    ap.add_argument("--keep-services", action="store_true", help="do not stop/delete services on exit")
    ap.add_argument("rest", nargs=argparse.REMAINDER, help="arguments passed to the overlay (after --)")
    args = ap.parse_args()

    if not is_admin():
        print("[bootstrap] 需要管理员权限（请右键以管理员身份运行 Start-POE2Radar-CN.cmd）", file=sys.stderr)
        return 2
    enable_privs()

    overlay = args.overlay
    if overlay is None:
        for c in (ROOT / "publish" / "POE2Radar.Overlay.exe", ROOT / "POE2Radar.Overlay.exe"):
            if c.is_file():
                overlay = c
                break
    if not args.load_only and (overlay is None or not overlay.is_file()):
        print("[bootstrap] 找不到 POE2Radar.Overlay.exe；请用 --overlay 指定路径", file=sys.stderr)
        return 2

    overlay_args = args.rest
    if overlay_args and overlay_args[0] == "--":
        overlay_args = overlay_args[1:]
    if not any(a == "--cn" for a in overlay_args):
        overlay_args = ["--cn", *overlay_args]

    ts_handle = None
    ts_created = False
    mini_created = False
    dse_handle = None
    ci_base = None
    pa = None
    original = None

    try:
        h = open_device(MINI_DEVICE)
        if h is not None:
            close_handle(h)
            print(f"[bootstrap] 已发现 {MINI_DEVICE}，复用现有内存服务", flush=True)
        else:
            ts_handle, ts_created = ensure_service(TS_SERVICE, TS_DEVICE, TS_DRIVER, "ThrottleStop")
            info = get_module_base("ci.dll")
            if not info:
                raise RuntimeError("找不到 ci.dll 模块基址")
            ci_base = info[0]
            rva = find_gcioptions_rva()
            if rva is None:
                raise RuntimeError("未能定位 g_CiOptions RVA")
            va = ci_base + rva
            print(f"[bootstrap] g_CiOptions VA = {va:#x} (RVA {rva:#x})", flush=True)

            idx = build_kernel_va_index()
            page = va & ~0xFFF
            if page not in idx:
                raise RuntimeError(f"Superfetch 索引中没有 g_CiOptions 页 {page:#x}")
            pa = idx[page] + (va & 0xFFF)
            original = struct.unpack("<I", ts_read(ts_handle, pa, 4))[0]
            print(f"[bootstrap] g_CiOptions PA = {pa:#x} value = {original:#x}", flush=True)
            if original != 0x6:
                raise RuntimeError("g_CiOptions 不是预期的 0x6；不修改系统")
            try:
                ts_write4(ts_handle, pa, 0)
                check = struct.unpack("<I", ts_read(ts_handle, pa, 4))[0]
                if check != 0:
                    raise RuntimeError("写入 g_CiOptions=0 后校验失败")
                mini_handle, mini_created = ensure_service(MINI_SERVICE, MINI_DEVICE, MINI_DRIVER, "MiniDrv")
                close_handle(mini_handle)
            finally:
                if ts_handle is not None and original is not None:
                    try:
                        ts_write4(ts_handle, pa, original)
                        restored = struct.unpack("<I", ts_read(ts_handle, pa, 4))[0]
                        print(f"[bootstrap] g_CiOptions 已恢复为 {restored:#x}", flush=True)
                    except Exception as e:
                        print(f"[bootstrap] 恢复 g_CiOptions 失败: {e}", file=sys.stderr)

        if args.load_only:
            print("[bootstrap] MiniDrv 已就绪（--load-only）", flush=True)
            if args.keep_services:
                return 0
            if mini_created:
                remove_service(MINI_SERVICE)
            if ts_created:
                remove_service(TS_SERVICE)
            return 0

        print(f"[bootstrap] 启动 {overlay}", flush=True)
        rc = subprocess.call([str(overlay), *overlay_args], cwd=str(overlay.parent))
        return rc
    finally:
        if ts_handle is not None:
            close_handle(ts_handle)
        if ts_created and not args.keep_services:
            remove_service(TS_SERVICE)
        if mini_created and not args.keep_services:
            remove_service(MINI_SERVICE)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:
        print(f"[bootstrap] 失败: {e}", file=sys.stderr)
        sys.exit(1)
