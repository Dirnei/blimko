# Sends one message to the bridge as the app does and prints the answer: ask.py SOCKET TYPE
import json, os, pwd, socket, sys
os.setuid(pwd.getpwnam('tester').pw_uid)  # nobody else may connect
s = socket.socket(socket.AF_UNIX)
s.settimeout(40)
s.connect(sys.argv[1])
if sys.argv[2] != 'state': s.sendall(json.dumps({'type': sys.argv[2], 'v': 1, 'id': 1}).encode() + b'\n')
for line in s.makefile():
    if json.loads(line).get('type') == ('state' if sys.argv[2] == 'state' else 'result'):
        print(line)
        break
