"""交替调用两个 Release 动态库，逐字节核对同一批音符，并输出中位耗时。"""
import ctypes as c
import statistics
import sys
import time

class Params(c.Structure):
    _fields_ = [(k, c.c_double) for k in ("beat", "align", "driven", "bps", "wave", "motion")] + [("custom", c.c_uint32), ("reserved", c.c_uint32)]

count = 4096
params = Params(1.5, 8, 2, 2, 20, 50, 1, 0)
inputs = (c.c_double * (7 * count))()
for i in range(count):
    inputs[i*7:i*7+7] = (i-128, i+64, 1.2, 4, 8, 300, 16)
outputs = [(c.c_double * (3 * count))() for _ in range(2)]
functions = []
for path in sys.argv[1:]:
    fn = c.CDLL(path).kg_core_motion_batch
    fn.argtypes = [c.POINTER(Params), c.POINTER(c.c_double), c.c_size_t, c.POINTER(c.c_double)]
    functions.append(fn)
if len(functions) != 2:
    raise SystemExit("需要 KG 和 KenomaGMK 两个动态库路径")
samples = [[], []]
for round_id in range(21):
    for idx in ((0, 1) if round_id % 2 else (1, 0)):
        start = time.perf_counter_ns()
        for _ in range(100):
            if functions[idx](c.byref(params), inputs, count, outputs[idx]) != 0:
                raise ValueError("批处理失败")
        if round_id:
            samples[idx].append((time.perf_counter_ns()-start)/100000)
if bytes(outputs[0]) != bytes(outputs[1]):
    raise ValueError("计算结果不一致")
print("4096 notes, microseconds/batch, KG / Kenoma:", *(statistics.median(s) for s in samples))
