# Counts how often a text is in the memory of a process: memory.py PROCESS TEXT
import re, sys
places = [sys.argv[2].encode(), sys.argv[2].encode('utf-16-le')]
found = 0
with open(f'/proc/{sys.argv[1]}/maps') as maps, open(f'/proc/{sys.argv[1]}/mem', 'rb', 0) as mem:
    for line in maps:
        m = re.match('([0-9a-f]+)-([0-9a-f]+) r', line)
        if not m or '[v' in line: continue
        start, end = int(m[1], 16), int(m[2], 16)
        try:
            mem.seek(start)
            data = mem.read(end - start)
        except (OSError, OverflowError): continue
        found += sum(data.count(p) for p in places)
print(found, 'times')
