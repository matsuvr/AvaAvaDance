import io
import shutil
import subprocess
import unittest
from contextlib import redirect_stderr
from pathlib import Path

from Tools import verify_formal as formal


class FormalChecks(unittest.TestCase):
    def test_shared_modules_and_local_changes(self):
        for path, expected in [
            ("Formal/MotionContract.tla", {"ExtensionQueue", "Workspace"}),
            ("Formal/ProjectJobs.tla", {"ProjectJobs", "Workspace"}),
            ("Formal/ProjectJobs.cfg", {"ProjectJobs"}),
            ("Assets/AvaAvaDance/Runtime/PlaybackRange.cs", {"Playback"}),
            ("Tests/FormalHarness/Program.cs", formal.REPLAY_MODELS),
            ("Tools/verify_formal.py", formal.VERIFIER_CHECKS),
        ]:
            with self.subTest(path=path):
                self.assertEqual(formal.affected_models({Path(path)}, formal.ROOT), expected)

    def test_open_must_be_able_to_commit(self):
        formal.check_jar()
        with formal.workspace() as directory:
            root = Path(directory)
            (root / "tmp").mkdir()
            source = root / "ProjectShaderOpen.tla"
            config = source.with_suffix(".cfg")
            shutil.copyfile(formal.SUITE / config.name, config)
            model = (formal.SUITE / source.name).read_text(encoding="utf-8")
            source.write_text(model.replace(r"\/ Commit", ""), encoding="utf-8")
            diagnostic = io.StringIO()
            with redirect_stderr(diagnostic), self.assertRaises(ValueError):
                formal.model_check(config, root, io.StringIO(), False)
            self.assertIn("Invariant OpenAvailable is violated", diagnostic.getvalue())

    def test_replay_rejects_a_stale_menu_click(self):
        with formal.workspace() as directory:
            root = Path(directory)
            cases = '["desktopMenu", 1, 2, 0]\n["desktopMenu", 1, 2, 1]\n'
            diagnostic = io.StringIO()
            with redirect_stderr(diagnostic), self.assertRaises(subprocess.CalledProcessError):
                formal.replay(cases, root, False)
            self.assertIn('TLC observation ["desktopMenu", 1, 2, 1]', diagnostic.getvalue())
            self.assertIn("context command identity", diagnostic.getvalue())
