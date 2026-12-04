import importlib.util
import sys
from pathlib import Path

sys.dont_write_bytecode = True
script, executable, output = sys.argv[1:]
spec = importlib.util.spec_from_file_location("sc_make_proto", script)
if spec is None or spec.loader is None:
    raise SystemExit("Could not load make_proto.py.")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
if not callable(getattr(module, "build", None)):
    raise SystemExit("make_proto.py does not expose build(executable); use a compatible sc_make_proto checkout.")
version, text = module.build(executable)
if text is None:
    raise SystemExit(f"No telemetry proto found in {executable}.")
with Path(output).open("x", encoding="utf-8", newline="\n") as destination:
    destination.write(text)
print(f"Extracted {version or 'unknown version'} from {executable}.")
