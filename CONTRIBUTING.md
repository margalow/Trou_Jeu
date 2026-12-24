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
