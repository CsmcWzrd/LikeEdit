#!/usr/bin/env python3
"""Black-box comparison contracts; independent patch application if installed."""
import hashlib
import os
from pathlib import Path
import random
import shutil
import subprocess
import sys
import tempfile
import unittest

BINARY = str(Path(sys.argv.pop(1)).resolve()) if len(sys.argv) > 1 else str(Path('likeedit').resolve())

class CLI(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix='likeedit-diff-cli-')
        self.root = Path(self.tmp.name)
        self.left = self.root / 'left.txt'
        self.right = self.root / 'right.txt'
    def tearDown(self):
        self.tmp.cleanup()
    def run_diff(self, left=b'old\n', right=b'new\n', options=(), code=1):
        self.left.write_bytes(left); self.right.write_bytes(right)
        result = self.invoke('-d', *options, self.left, self.right)
        self.assertEqual(result.returncode, code, result.stderr)
        self.assertEqual(self.left.read_bytes(), left)
        self.assertEqual(self.right.read_bytes(), right)
        return result
    def invoke(self, *args, cwd=None):
        env=os.environ.copy();env['LIKEEDIT_HISTORY_FILE']=str(self.root/'history.dat')
        return subprocess.run([BINARY, *map(str,args)], input=b'', stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, timeout=12, cwd=cwd, env=env)
    def test_help_version(self):
        self.assertIn(b'1.4.0', self.invoke('--version').stdout)
        self.assertIn(b'-d', self.invoke('--help').stdout)
        self.assertIn(b'Exit codes', self.invoke('-d', '--help').stdout)
    def test_empty_identical(self):
        self.assertEqual(self.run_diff(b'', b'', code=0).stdout, b'')
        self.assertEqual(self.run_diff(b'a\n', b'a\n', code=0).stdout, b'')
    def test_text_replacement(self):
        p=self.run_diff(b'one\ntwo\nthree\n', b'one\nTWO\nthree\n')
        self.assertIn(b'@@ -1,3 +1,3 @@',p.stdout)
        self.assertIn(b'-two\n+TWO\n',p.stdout)
        self.assertNotIn(b'\x1b',p.stdout)
    def test_insert_and_delete_empty(self):
        self.assertIn(b'@@ -0,0 +1 @@', self.run_diff(b'',b'a\n').stdout)
        self.assertIn(b'@@ -1 +0,0 @@', self.run_diff(b'a\n',b'').stdout)
    def test_no_final_newline(self):
        self.assertIn(b'\\ No newline at end of file',self.run_diff(b'x\n',b'x').stdout)
        self.run_diff(b'x\n',b'x',options=('--ignore-eol',))
    def test_line_endings(self):
        p=self.run_diff(b'x\r\n',b'x\n')
        self.assertIn(b'-x\r\n+x\n',p.stdout)
        self.run_diff(b'x\r\n',b'x\n',options=('--ignore-eol',),code=0)
    def test_bom_is_significant(self):
        p=self.run_diff(b'\xef\xbb\xbfx\n',b'x\n')
        self.assertIn(b'-\xef\xbb\xbfx',p.stdout)
    def test_unicode(self):
        self.run_diff('A\n日本語 café 🚀\n'.encode(), 'A\n日本語 cafe 🚀\n'.encode())
    def test_ignore_space_case(self):
        self.run_diff(b'A \tB\r\n',b'ab\n',options=('-w','-i','--ignore-eol'),code=0)
        self.run_diff('Ä\n'.encode(),'ä\n'.encode(),options=('-i',))
    def test_context(self):
        p=self.run_diff(b'a\nb\nc\nd\ne\n',b'a\nb\nX\nd\ne\n',options=('--unified=0',))
        self.assertIn(b'@@ -3 +3 @@',p.stdout)
        self.assertNotIn(b' a\n',p.stdout)
        self.run_diff(options=('--context','10001'),code=2)
        self.run_diff(options=('--context','-1'),code=2)
    def test_brief(self):
        self.assertTrue(self.run_diff(options=('--brief',)).stdout.startswith(b'DIFFERENT'))
        self.assertTrue(self.run_diff(b'abc',b'abc',options=('--brief',),code=0).stdout.startswith(b'IDENTICAL'))
    def test_binary(self):
        self.assertIn(b'Binary',self.run_diff(b'a\0b',b'a\0c').stdout)
        self.run_diff(b'\xff\x00',b'\xff\x00',code=0)
        self.run_diff(b'\xff',b'\xfe')
    def test_bad_arguments(self):
        for args in [('-d',),('-d','one'),('-d','1','2','3'),('-d','--bogus','1','2'),('--bogus',)]:
            self.assertEqual(self.invoke(*args).returncode,2,args)
        self.run_diff(options=('--unified','--interactive'),code=2)
        self.run_diff(options=('--interactive',),code=2)
    @unittest.skipIf(os.name=='nt','POSIX output error checks')
    def test_output_failure(self):
        self.left.write_bytes(b'a\n');self.right.write_bytes(b'b\n')
        env=os.environ.copy();env['LIKEEDIT_HISTORY_FILE']=str(self.root/'history.dat')
        if Path('/dev/full').exists():
            with open('/dev/full','wb') as out:
                p=subprocess.run([BINARY,'-d',str(self.left),str(self.right)],stdin=subprocess.DEVNULL,stdout=out,stderr=subprocess.PIPE,timeout=5,env=env)
            self.assertEqual(p.returncode,2,p.stderr)
        p=subprocess.Popen([BINARY,'-d',str(self.left),str(self.right)],stdin=subprocess.DEVNULL,stdout=subprocess.PIPE,stderr=subprocess.PIPE,env=env)
        p.stdout.close()
        p.wait(timeout=5)
        self.assertEqual(p.returncode,2,p.stderr.read())
        p.stderr.close()
    def test_missing_mixed_and_links(self):
        self.left.write_text('a')
        self.assertEqual(self.invoke('-d',self.left,self.right).returncode,2)
        self.assertEqual(self.invoke('-d',self.left,self.root).returncode,2)
        if os.name!='nt':
            self.right.symlink_to(self.left)
            self.assertEqual(self.invoke('-d',self.left,self.right).returncode,2)
    def test_paths_and_option_terminator(self):
        a=self.root/'-old';b=self.root/'-new'
        a.write_bytes(b'a');b.write_bytes(b'b')
        p=self.invoke('-d','--','-old','-new',cwd=self.root)
        self.assertEqual(p.returncode,1)
        a=self.root/'hello 日本語.c';b=self.root/'world café.c'
        a.write_bytes(b'a');b.write_bytes(b'b')
        self.assertEqual(self.invoke('-d',a,b).returncode,1)
    def test_oversize_refused(self):
        self.left.touch()
        with self.left.open('wb') as f:f.truncate(128*1024*1024+1)
        self.right.write_bytes(b'')
        p=self.invoke('-d',self.left,self.right)
        self.assertEqual(p.returncode,2,p.stderr)
    @unittest.skipIf(os.name=='nt','POSIX FIFO')
    def test_fifo_does_not_block(self):
        os.mkfifo(self.left);self.right.write_bytes(b'a')
        self.assertEqual(self.invoke('-d',self.left,self.right).returncode,2)
    @unittest.skipIf(os.name=='nt','POSIX access checks')
    def test_unreadable_error(self):
        if os.geteuid()==0:self.skipTest('root can read mode 000')
        self.left.write_bytes(b'a');self.right.write_bytes(b'b')
        self.left.chmod(0)
        try:self.assertEqual(self.invoke('-d',self.left,self.right).returncode,2)
        finally:self.left.chmod(0o600)
    def make_dirs(self):
        a=self.root/'old';b=self.root/'new';a.mkdir();b.mkdir();return a,b
    def test_directory_tree(self):
        a,b=self.make_dirs()
        for d in (a,b):
            (d/'same').write_bytes(b'equal\n');(d/'nested').mkdir()
            (d/'.hidden').write_bytes(b'visible to scan\n')
        (a/'nested'/'change.c').write_bytes(b'int x=1;\n')
        (b/'nested'/'change.c').write_bytes(b'int x=2;\n')
        (a/'only-old').write_bytes(b'old\n');(b/'only-new').write_bytes(b'new\n')
        (a/'empty-old').mkdir();(b/'empty-new').mkdir()
        (a/'type').mkdir();(b/'type').write_bytes(b'file')
        (a/'blob').write_bytes(b'a\0b');(b/'blob').write_bytes(b'a\0c')
        p=self.invoke('-d','--brief',a,b)
        self.assertEqual(p.returncode,1,p.stderr)
        for marker in (b'identical',b'changed',b'left-only',b'right-only',b'type-mismatch',b'binary-different',b'.hidden',b'empty-old/',b'empty-new/'):
            self.assertIn(marker,p.stdout)
        q=self.invoke('-d',a,b)
        self.assertEqual(q.returncode,1,q.stderr)
        self.assertIn(b'-int x=1;\n+int x=2;\n',q.stdout)
    def test_directory_equal_and_options(self):
        a,b=self.make_dirs()
        self.assertEqual(self.invoke('-d',a,b).returncode,0)
        (a/'x').write_bytes(b'A \r\n');(b/'x').write_bytes(b'a\n')
        p=self.invoke('-d','-w','-i','--ignore-eol',a,b)
        self.assertEqual(p.returncode,0,p.stderr);self.assertEqual(p.stdout,b'')
    @unittest.skipIf(os.name=='nt','POSIX links and special files')
    def test_directory_links_special_and_control_names(self):
        a,b=self.make_dirs()
        for d in (a,b):(d/'cycle').symlink_to(d,target_is_directory=True)
        (a/'different-link').symlink_to('targetA');(b/'different-link').symlink_to('targetB')
        (a/'bad\nname').write_bytes(b'a')
        p=self.invoke('-d','--brief',a,b)
        self.assertEqual(p.returncode,1,p.stderr)
        self.assertIn(b'symlink-different',p.stdout)
        self.assertIn(b'bad\\nname',p.stdout)
        os.mkfifo(a/'fifo')
        p=self.invoke('-d','--brief',a,b)
        self.assertEqual(p.returncode,2,p.stderr);self.assertIn(b'error',p.stdout)
    @unittest.skipUnless(shutil.which('patch'),'GNU/compatible patch unavailable')
    def test_patches_reconstruct_target_bytes(self):
        rng=random.Random(734)
        atoms=[b'a',b'b',b'c',b'',b'\t x', 'café'.encode(), '🚀'.encode()]
        for case in range(120):
            def document():
                n=rng.randrange(0,18)
                result=b''.join(rng.choice(atoms)+rng.choice([b'\n',b'\r\n']) for _ in range(n))
                if result and rng.randrange(3)==0:result=result[:-1]
                if rng.randrange(8)==0:result=b'\xef\xbb\xbf'+result
                return result
            left,right=document(),document()
            p=self.run_diff(left,right,options=('--unified='+str(rng.randrange(6)),),code=int(left!=right))
            if left==right:continue
            target=self.root/'patch-target';target.write_bytes(left)
            result=subprocess.run(['patch','--binary','--batch',str(target)],input=p.stdout,stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=5)
            self.assertEqual(result.returncode,0,(case,result.stdout,result.stderr,p.stdout))
            self.assertEqual(target.read_bytes(),right,case)

if __name__=='__main__':
    unittest.main(verbosity=2)
