#!/usr/bin/env python3
"""Exercise actual terminal navigation, refresh, resize, and read-only inputs."""
import errno
import fcntl
import os
from pathlib import Path
import pty
import re
import select
import signal
import struct
import subprocess
import sys
import tempfile
import termios
import time
import unittest

BINARY=str(Path(sys.argv.pop(1)).resolve())

class Terminal:
    def __init__(self,*args,rows=24,cols=110):
        self.master,self.slave=pty.openpty()
        fcntl.ioctl(self.slave,termios.TIOCSWINSZ,struct.pack('HHHH',rows,cols,0,0))
        self.before=termios.tcgetattr(self.slave)
        env=os.environ.copy();env['TERM']='xterm-256color'
        self.history_dir=tempfile.TemporaryDirectory(prefix='likeedit-pty-history-')
        env['LIKEEDIT_HISTORY_FILE']=str(Path(self.history_dir.name)/'history.dat')
        env['LC_ALL']='en_US.UTF-8' if sys.platform=='darwin' or 'bsd' in sys.platform else 'C.UTF-8'
        self.process=subprocess.Popen([BINARY,*map(str,args)],stdin=self.slave,stdout=self.slave,
                                       stderr=self.slave,env=env,start_new_session=True)
        self.output=bytearray()
        try:self.wait_for(b'LikeEdit')
        except Exception:
            self.close()
            raise
    def drain(self,duration=.10):
        end=time.monotonic()+duration
        while time.monotonic()<end:
            ready,_,_=select.select([self.master],[],[],min(.04,max(0,end-time.monotonic())))
            if ready:
                try:
                    chunk=os.read(self.master,65536)
                    if not chunk:break
                    self.output.extend(chunk)
                except OSError as e:
                    if e.errno!=errno.EIO:raise
                    break
    def wait_for(self,marker,timeout=5,start=0):
        end=time.monotonic()+timeout
        def visible():return re.sub(rb'\x1b\[[0-9;?]*[A-Za-z]',b'',bytes(self.output[start:]))
        while marker not in visible() and time.monotonic()<end:
            self.drain(.05)
        if marker not in visible():
            raise AssertionError(f'missing {marker!r}; process={self.process.poll()}; tail={self.output[-1000:]!r}')
    def send(self,keys,duration=.10):
        offset=len(self.output);os.write(self.master,keys);self.drain(duration);return offset
    def plain(self):
        # Each cell may have an absolute cursor position; strip those for labels.
        return re.sub(rb'\x1b\[[0-9;?]*[A-Za-z]',b'',bytes(self.output))
    def finish(self,expected):
        end=time.monotonic()+5
        while self.process.poll() is None and time.monotonic()<end:self.drain(.05)
        if self.process.poll() is None:raise AssertionError('terminal did not exit')
        if self.process.returncode!=expected:raise AssertionError((self.process.returncode,self.output[-2000:]))
        if termios.tcgetattr(self.slave)!=self.before:raise AssertionError('terminal settings were not restored')
    def close(self):
        if self.process.poll() is None:self.process.kill();self.process.wait(timeout=3)
        os.close(self.master);os.close(self.slave);self.history_dir.cleanup()

class PTY(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory(prefix='likeedit-diff-pty-');self.root=Path(self.tmp.name)
        self.a=self.root/'old.c';self.b=self.root/'new.c'
        self.old=b'first\nold one\nsame 1\nsame 2\nsame 3\nold two\nend\n'
        self.new=b'first\nnew one\nsame 1\nsame 2\nsame 3\nnew two\nend\n'
        self.a.write_bytes(self.old);self.b.write_bytes(self.new)
        self.terminals=[]
    def tearDown(self):
        for t in self.terminals:t.close()
        self.tmp.cleanup()
    def start(self,*args,**kw):
        t=Terminal(*args,**kw);self.terminals.append(t);return t
    def test_file_keys_hunks_readonly_and_restore(self):
        t=self.start('-d',self.a,self.b)
        t.send(b'n');t.send(b'p');t.send(b']c');t.send(b'[c')
        t.send(b'\tlll0');t.send(b'\x1b[6~');t.send(b'\x1b[5~');t.send(b'gG')
        t.send(b'?');t.send(b'?')
        # Editor-like destructive/save keys must have no effect in diff mode.
        t.send(b'ixdd\x13');t.send(b'q');t.finish(1)
        output=t.plain()
        self.assertIn(b'READ ONLY',output);self.assertIn(b'change 2/2',output)
        self.assertIn(b'change 1/2',output);self.assertIn(b'DIFF VIEW HELP',output)
        self.assertEqual(self.a.read_bytes(),self.old);self.assertEqual(self.b.read_bytes(),self.new)
    def test_refresh_observes_equality(self):
        t=self.start('-d',self.a,self.b)
        self.b.write_bytes(self.old)
        t.send(b'r');t.send(b'q');t.finish(0)
        self.assertIn(b'Inputs reloaded',t.plain())
    def test_directory_open_return_filter_refresh(self):
        a=self.root/'left';b=self.root/'right';a.mkdir();b.mkdir()
        (a/'a.c').write_bytes(self.old);(b/'a.c').write_bytes(self.new)
        (a/'same').write_bytes(b'=' );(b/'same').write_bytes(b'=')
        t=self.start('-d',a,b)
        t.send(b'\r');t.send(b'n');t.send(b'q')
        t.send(b'f');t.send(b'?');t.send(b'?');t.send(b'r');t.send(b'q');t.finish(1)
        output=t.plain()
        for marker in [b'DIRECTORY DIFF',b'LikeEdit DIFF',b'differences only',b'Directory comparison refreshed']:
            self.assertIn(marker,output)
        self.assertEqual((a/'a.c').read_bytes(),self.old)
        self.assertEqual((b/'a.c').read_bytes(),self.new)
    def test_nested_refresh_updates_directory_status(self):
        a=self.root/'left';b=self.root/'right';a.mkdir();b.mkdir()
        (a/'a.c').write_bytes(self.old);(b/'a.c').write_bytes(self.old)
        t=self.start('-d',a,b);t.send(b'\r')
        (b/'a.c').write_bytes(self.new)
        t.send(b'r');t.send(b'q');t.send(b'q');t.finish(1)
        self.assertIn(b'1 differences',t.plain())
    @unittest.skipIf(os.geteuid()==0,'root can traverse mode 000')
    def test_inaccessible_descendant_not_treated_as_empty(self):
        a=self.root/'left';b=self.root/'right';a.mkdir();b.mkdir()
        (a/'locked').mkdir();(b/'locked').mkdir();(b/'locked'/'file.c').write_bytes(self.new)
        (a/'locked').chmod(0)
        try:
            t=self.start('-d',a,b);t.send(b'j');t.send(b'\r');t.send(b'q');t.finish(2)
            self.assertIn(b'Cannot open incomplete comparison',t.plain())
            self.assertNotIn(b'LikeEdit DIFF |',t.plain())
        finally:(a/'locked').chmod(0o700)
    def test_resize_and_unicode_controls(self):
        self.a.write_bytes('界\u0301 café 🚀\told\n'.encode()+b'\x1b[31m untrusted\n')
        self.b.write_bytes('界\u0301 café 🚀\tnew\n'.encode()+b'\x1b[31m untrusted\n')
        t=self.start('-d',self.a,self.b)
        fcntl.ioctl(t.slave,termios.TIOCSWINSZ,struct.pack('HHHH',5,25,0,0));os.kill(t.process.pid,signal.SIGWINCH)
        t.drain(.15);self.assertIn(b'Enlarge terminal',t.plain())
        fcntl.ioctl(t.slave,termios.TIOCSWINSZ,struct.pack('HHHH',30,120,0,0));os.kill(t.process.pid,signal.SIGWINCH)
        t.drain(.15);t.send(b'hl');t.send(b'q');t.finish(1)
        self.assertIn('🚀'.encode(),t.output)
        self.assertNotIn(b'\x1b[31m untrusted',t.output)
    def test_empty_and_binary_view(self):
        for left,right,expected in [(b'',b'',0),(b'a\0b',b'a\0c',1)]:
            self.a.write_bytes(left);self.b.write_bytes(right)
            t=self.start('-d',self.a,self.b);t.send(b'q');t.finish(expected)
    def test_external_terminate_restores(self):
        t=self.start('-d',self.a,self.b)
        os.kill(t.process.pid,signal.SIGTERM);t.finish(128+signal.SIGTERM)

if __name__=='__main__':unittest.main(verbosity=2)
