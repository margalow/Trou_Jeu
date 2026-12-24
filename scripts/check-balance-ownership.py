#!/usr/bin/env python3
"""Gate balance changes using GitHub identities, never spoofable Git authors."""

import json
import os
import sys
from pathlib import Path
from urllib.request import Request, urlopen

OWNER_ID = 368200084
OWNER_LOGIN = "MaxMarave"
CONTEXT = "Balance ownership"
PROTECTED_PATHS = {
    "Assets/Settings/Balance.meta",
    ".github/workflows/balance-ownership.yml",
    "scripts/check-balance-ownership.py",
}
LEGACY_FACTIONS = {
    f"Assets/Scripts/Factions/{name}.asset{suffix}"
    for name in ("Bleu", "Jaune", "Rouge")
    for suffix in ("", ".meta")
}


def protected(path):
    return (path.startswith("Assets/Settings/Balance/")
            or path in PROTECTED_PATHS or path in LEGACY_FACTIONS)


def evaluate(files, author_id, sender_id):
    changed = sorted({path for item in files
                      for path in (item["filename"], item.get("previous_filename", ""))
                      if protected(path)})
    if not changed:
        return True, "No balance changes.", changed
    allowed = author_id == OWNER_ID and sender_id == OWNER_ID
    message = (f"Balance changes submitted by @{OWNER_LOGIN}." if allowed else
               f"Only @{OWNER_LOGIN} may open or update a PR changing balance assets.")
    return allowed, message, changed


def api(repository, endpoint, payload=None):
    request = Request(
        f"{os.environ.get('GITHUB_API_URL', 'https://api.github.com')}/repos/{repository}/{endpoint}",
        data=json.dumps(payload).encode() if payload is not None else None,
        headers={
            "Authorization": f"Bearer {os.environ['GITHUB_TOKEN']}",
            "Accept": "application/vnd.github+json",
            "Content-Type": "application/json",
            "X-GitHub-Api-Version": "2022-11-28",
        },
    )
    with urlopen(request, timeout=30) as response:
        return json.load(response)


def main():
    event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())
    repository = os.environ["GITHUB_REPOSITORY"]
    number = event["pull_request"]["number"]
    sha = event["pull_request"]["head"]["sha"]

    def status(state, description):
        # pull_request_target runs against the base SHA. Explicitly attach the
        # required status to the PR head, not to that base commit.
        api(repository, f"statuses/{sha}", {
            "state": state, "context": CONTEXT, "description": description,
            "target_url": f"{os.environ['GITHUB_SERVER_URL']}/{repository}/actions/runs/{os.environ['GITHUB_RUN_ID']}",
        })

    current = api(repository, f"pulls/{number}")
    if current["head"]["sha"] != sha:
        print("Ignoring superseded PR event.")
        return 0

    status("pending", "Checking balance ownership.")
    try:
        files = []
        for page in range(1, 31):
            batch = api(repository, f"pulls/{number}/files?per_page=100&page={page}")
            files.extend(batch)
            if len(batch) < 100:
                break
        if len(files) != current["changed_files"]:
            raise RuntimeError("Incomplete PR file list; refusing to skip ownership checks.")

        # Do not publish a result for a file list that changed during pagination.
        if api(repository, f"pulls/{number}")["head"]["sha"] != sha:
            print("PR updated during validation; a newer run will check it.")
            return 0
        allowed, message, changed = evaluate(
            files, current["user"]["id"], event["sender"]["id"])
        print(message)
        for path in changed:
            print(f"  {path}")
        status("success" if allowed else "failure", message)
        return 0 if allowed else 1
    except Exception:
        status("error", "Ownership validation failed; see workflow logs.")
        raise


if __name__ == "__main__":
    sys.exit(main())
