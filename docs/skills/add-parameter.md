# Add parameter

Input: `<parameter-name> <short developer description>`. Infer type, units and scope from the description and existing code. Ask only when ambiguity prevents a meaningful implementation.

## Find and implement

Read `CONTRIBUTING.md` and `scripts/check_balance_ownership.py`. Inspect the working tree and preserve unrelated edits.

Search gameplay code, settings classes and relevant scene/prefab/asset serialization for the requested concept, synonyms and existing values. Trace runtime consumers: saved Inspector values can differ from C# initializers. Do not equate unrelated occurrences of the same number.

- If an appropriate settings field already exists, reuse it rather than duplicate it.
- If a value is hardcoded, extract it into the appropriate serialized settings field and replace its relevant consumers. Preserve its value, units and behavior, including intentional per-instance or per-faction differences.
- If new, create the field with a sensible initial value and connect the described behavior where clear. Do not invent a gameplay feature when only a field was requested; explicitly report a field with no consumer.

Prefer the existing domain class: `FactionBalanceSettings` for manager-wide faction tuning and `FactionData` for per-faction tuning. Inspect existing configuration for other domains. If a new settings class is necessary, add its Unity `.meta` with a fresh GUID. Report the asset creation and reference setup Max must complete. Keep the current runtime configuration working until the new asset can be wired; do not activate an unassigned required reference or introduce a duplicate fallback configuration.

## Attributes and saved values

Follow surrounding serialization conventions: public fields in existing settings classes, or `[SerializeField]` for private fields. Add a useful `[Tooltip]` with meaning and units. Use `[Min]` for real lower bounds, `[Range]` for known bounded intervals, and `[Header]` only for useful grouping. Do not assume all numbers must be positive or all fractions bounded by 1. Inspector attributes do not replace runtime validation where required.

For a serialized rename on the same object, use `[FormerlySerializedAs("oldName")]` and `using UnityEngine.Serialization;` to preserve saved data. This does not migrate values between components and ScriptableObjects: inspect and describe any required cross-object migration instead of silently resetting saved values.

Initializers supply initial values; they do not override existing saved asset fields. Check effective configuration where possible and report any unverified Unity initialization or migration behavior.

## Preserve Max's ownership

Developers own field definitions and gameplay code; Max owns the protected saved configuration. Leave every path protected by the ownership checker untouched, including assets, metadata and policy files. Do not weaken the gate or discard pre-existing user edits.

If activation requires protected asset changes, finish independent code work and specify the exact asset, field, intended value, reference and migration steps for Max. Distinguish a ready-to-use change from code preparation awaiting his asset updates. Leave unrelated Unity-generated changes out of the work.

## Verify and report

Review the diff, find missed consumers and unintended duplicate settings, and run relevant available checks when behavior changes. State when Unity compilation or runtime verification was unavailable. Summarize the field, class, consumers, initial value and units, and any concrete steps remaining for Max. Do not commit or open a PR unless requested.
