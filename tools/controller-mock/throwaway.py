"""Throwaway browser profiles for the checks. Each is about 200 MB: whatever happens, they are gone when the script ends."""
import atexit, os, shutil, subprocess, tempfile, time

_made = []


def profile(prefix):
    path = tempfile.mkdtemp(prefix=prefix)
    _made.append(path)
    return path


@atexit.register
def clean():
    """Closes every browser still using one of OUR profiles (also helpers that outlived their parent), then removes the profiles."""
    if not _made:
        return
    names = "|".join(os.path.basename(p) for p in _made)
    if os.name == "nt":
        subprocess.run(["powershell", "-NoProfile", "-Command", "Get-CimInstance Win32_Process | Where-Object { $_.Name -in 'chrome.exe','msedge.exe','chromium.exe' -and $_.CommandLine -match '%s' } | "
                        "ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }" % names], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    else:
        subprocess.run(["pkill", "-f", names], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    for path in _made:
        for _ in range(20):
            shutil.rmtree(path, ignore_errors=True)
            if not os.path.exists(path):
                break
            time.sleep(0.25)
        else:
            print("could not remove the throwaway browser profile " + path)
    _made.clear()
