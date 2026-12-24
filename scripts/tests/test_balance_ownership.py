import importlib.util
import json
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

spec = importlib.util.spec_from_file_location(
    "balance_ownership", Path(__file__).parents[1] / "check-balance-ownership.py")
policy = importlib.util.module_from_spec(spec)
spec.loader.exec_module(policy)


class BalanceOwnershipTests(unittest.TestCase):
    def allowed(self, files, author=1, sender=1):
        return policy.evaluate(files, author, sender)[0]

    def test_code_and_effects_are_open_to_everyone(self):
        self.assertTrue(self.allowed([
            {"filename": "Assets/Scripts/Factions/FactionManager.cs"},
            {"filename": "Assets/FX/FX_Death.prefab"},
            {"filename": "Assets/Scenes/Scene_Base.unity"},
        ]))

    def test_other_authors_cannot_change_balance(self):
        self.assertFalse(self.allowed([
            {"filename": "Assets/Settings/Balance/FactionBalance.asset"}]))

    def test_max_needs_no_reviewer(self):
        self.assertTrue(self.allowed([
            {"filename": "Assets/Settings/Balance/Jaune.asset"}],
            policy.OWNER_ID, policy.OWNER_ID))

    def test_someone_else_updating_maxs_pr_is_blocked(self):
        self.assertFalse(self.allowed([
            {"filename": "Assets/Settings/Balance/Jaune.asset"}],
            policy.OWNER_ID, 1))

    def test_max_updating_someone_elses_pr_is_blocked(self):
        self.assertFalse(self.allowed([
            {"filename": "Assets/Settings/Balance/Jaune.asset"}],
            1, policy.OWNER_ID))

    def test_renaming_out_of_the_folder_cannot_bypass_the_check(self):
        self.assertFalse(self.allowed([{
            "filename": "Assets/Other.asset",
            "previous_filename": "Assets/Settings/Balance/Jaune.asset",
        }]))

    def test_renaming_into_the_folder_is_protected(self):
        self.assertFalse(self.allowed([{
            "filename": "Assets/Settings/Balance/Other.asset",
            "previous_filename": "Assets/Other.asset",
        }]))

    def test_policy_and_legacy_paths_are_protected(self):
        for path in policy.PROTECTED_PATHS | policy.LEGACY_FACTIONS:
            with self.subTest(path=path):
                self.assertFalse(self.allowed([{"filename": path}]))

    def test_meta_files_and_deletions_are_protected(self):
        self.assertFalse(self.allowed([{
            "filename": "Assets/Settings/Balance/Jaune.asset.meta",
            "status": "removed",
        }]))


class BalanceStatusTests(unittest.TestCase):
    def run_policy(self, author=1, sender=1, count=1, current_sha="pr-head"):
        event = {
            "pull_request": {"number": 42, "head": {"sha": "pr-head"}},
            "sender": {"id": sender},
        }
        pr = {"head": {"sha": current_sha}, "user": {"id": author},
              "changed_files": count}
        files = [{"filename": "Assets/Settings/Balance/FactionBalance.asset"}]
        statuses = []

        def fake_api(repository, endpoint, payload=None):
            if endpoint.startswith("statuses/"):
                statuses.append((endpoint, payload))
                return {}
            if endpoint == "pulls/42":
                return pr
            if endpoint.startswith("pulls/42/files?"):
                return files
            self.fail(f"Unexpected API endpoint: {endpoint}")

        with tempfile.TemporaryDirectory() as folder:
            event_path = Path(folder) / "event.json"
            event_path.write_text(json.dumps(event))
            with patch.dict(os.environ, {
                "GITHUB_EVENT_PATH": str(event_path),
                "GITHUB_REPOSITORY": "owner/repo",
                "GITHUB_SERVER_URL": "https://github.com",
                "GITHUB_RUN_ID": "123",
            }), patch.object(policy, "api", side_effect=fake_api):
                try:
                    result = policy.main()
                except RuntimeError as error:
                    result = error
        return result, statuses

    def test_allowed_status_is_attached_to_the_pr_head(self):
        result, statuses = self.run_policy(policy.OWNER_ID, policy.OWNER_ID)
        self.assertEqual(result, 0)
        self.assertEqual([s[1]["state"] for s in statuses], ["pending", "success"])
        self.assertTrue(all(s[0] == "statuses/pr-head" for s in statuses))
        self.assertTrue(all(s[1]["context"] == "Balance ownership" for s in statuses))

    def test_unauthorized_changes_publish_a_failing_status(self):
        result, statuses = self.run_policy()
        self.assertEqual(result, 1)
        self.assertEqual(statuses[-1][1]["state"], "failure")

    def test_incomplete_file_lists_fail_closed(self):
        result, statuses = self.run_policy(count=2)
        self.assertIsInstance(result, RuntimeError)
        self.assertEqual(statuses[-1][1]["state"], "error")

    def test_old_events_cannot_overwrite_the_current_status(self):
        result, statuses = self.run_policy(current_sha="newer-head")
        self.assertEqual(result, 0)
        self.assertEqual(statuses, [])


if __name__ == "__main__":
    unittest.main()
