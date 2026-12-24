# Font assets

Commit TextMesh Pro font assets and their `.meta` files together. Keep the
custom BalsamiqSans and Biological UI fonts static. The default and fallback
fonts remain dynamic to support characters outside the prebuilt UI atlases.

Dynamic fonts can acquire generated glyph tables and atlas textures during
editor use. The project's `DynamicFontSaveProcessor` automatically clears that
generated data whenever Unity saves a dynamic font asset under `Assets/`.
Font settings, source font references and GUIDs are preserved; static fonts
are left untouched. Dynamic fonts regenerate their glyphs when text is rendered.
No terminal command, menu action or per-person setup is needed: save normally
in Unity and commit through your usual Git client.

Do not manually combine glyph tables or atlas texture data during a conflict.
Choose a complete valid font asset, reapply any intended settings in Unity,
and save normally. Preserve the `.meta` GUID so existing
text and materials continue to resolve their references.

The conflict-marker check runs automatically on pushes and pull requests.
Developers can also run `python3 scripts/check-conflict-markers.py` locally.
Configure the CI check as a required status check in
GitHub branch protection if merges must be blocked when it fails.

# Gameplay balance

Max edits the assets in `Assets/Settings/Balance/` directly in Unity's Inspector.
`FactionBalance.asset` contains the faction tick interval and spawn placement
settings. `Bleu.asset`, `Jaune.asset` and `Rouge.asset` contain the per-faction
settings. Scenes reference these assets; they do not carry a second copy of
the manager's balance values. Existing values and faction GUIDs are preserved.
The first migration covers factions only; player, camera and jelly settings
are still on their existing components.

Save in Unity before committing. For live tuning, select the settings asset
in the Project window. ScriptableObject edits in Play mode can persist in the
Editor, so restore experimental values before committing if they were only a test.

## Who can submit balance changes

The `Balance ownership` status accepts balance changes only when both the PR
author and the account that opened, reopened or updated it are Max's GitHub
account (`@MaxMarave`, account ID `368200084`). Max does not need to approve
his own PR or ask for another person's approval. Other contributors' PRs pass
this check as long as they do not touch the protected files. If someone else
updates Max's PR, Max must take over the branch and submit the intended changes
himself, or reopen the PR himself after checking the complete diff.

The check also covers renames, deletions, metadata, legacy faction asset paths,
and the ownership policy itself. It uses GitHub event identities, not Git commit
author names or emails. A PR can contain commits from several people: this
policy identifies who submits the complete change, not who typed each line.
It is a merge gate, not a local filesystem lock or a restriction on local commits.
Repository administrators can still change or disable the server-side policy.

The ownership workflow runs the trusted base branch policy using
`pull_request_target`; it never executes PR code. It publishes the required
status explicitly on the PR head commit.

## One-time GitHub activation (repository administrator)

1. Publish the initial migration and workflows on `main` before enabling the
   required check. They must be present on the base branch to run.
2. In GitHub **Settings > Rules > Rulesets**, import `.github/main-ruleset.json`
   using **New ruleset > Import a ruleset**, or create equivalent rules for `main`.
3. Keep the ruleset active, require PRs and the `Balance ownership` and
   `conflict-markers` checks, require up-to-date branches, and leave the bypass
   list empty. Required approvals are **0** and code-owner approval is **off**.
4. Verify with a PR changing only code (allowed), a non-Max PR changing a balance
   asset (blocked), and a Max PR changing that asset (allowed without a review).

Without this server-side activation, a red CI result does not prevent merges
or direct pushes. `CODEOWNERS` is intentionally not used to enforce this policy:
required owner approval would prevent Max from approving his own PR.

If the migration is delivered as a PR after the gate is active, Max must submit
it because it changes protected assets. Moving assets in Unity must preserve
their `.meta` GUIDs; never recreate them with new GUIDs.
