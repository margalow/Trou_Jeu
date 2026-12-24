# Font assets

Commit TextMesh Pro font assets and their `.meta` files together. Keep the
custom BalsamiqSans and Biological UI fonts static. The default and fallback
fonts remain dynamic to support characters outside the prebuilt UI atlases.

Dynamic fonts can acquire generated glyph tables and atlas textures during
editor use. Before committing a deliberate change to a dynamic font, use its
Inspector context menu to clear dynamic data, then save the asset. Review the
diff to make sure the intended font settings remain. If the font was changed
only by previewing text, discard that incidental change instead.

Do not manually combine glyph tables or atlas texture data during a conflict.
Choose a complete valid font asset, reapply any intended settings in Unity,
and clear its dynamic data before saving. Preserve the `.meta` GUID so existing
text and materials continue to resolve their references.

Run `python3 scripts/check-conflict-markers.py` before committing. The same check
runs on pushes and pull requests. Configure it as a required status check in
GitHub branch protection if merges must be blocked when it fails.
