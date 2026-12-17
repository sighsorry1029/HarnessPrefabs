# Pinned ServerSync input

- Baseline: `valheim-1.0.32-r2`, assembly version `1.0.0.0`, file version `1.0.0.2`.
- SHA-256: `b4228ff5275b02fb5ef3e939fb798b10e4178f84c565cee6dc0373731a653f72`.
- Source: https://github.com/blaxxun-boop/ServerSync/tree/c57c2aa54e07cdcc7630d6068699ea781622323e (MIT-0; license retained alongside the DLL).
- Built against original Valheim 1.0.32 references. The login buffer releases temporary queues while preserving admin checks, configuration messages and packet ordering.
- Replaces `valheim-1.0.7-r1` (`b4dd786997f4e90d770f09ef3e9d64154754fe7e8edfb4841795751895b35846`).
- Vendored here and internalized into HarnessPrefabs by the existing ILRepack target. Do not install this library as a standalone BepInEx plugin.
- Reproduction sources and verification: `C:/Users/blizz/.codex/references/valheim/integrations/serversync/versions/valheim-1.0.32-r2/`.
- Library static/isolated validation is distinct from actual host, dedicated server and crossplay testing of this mod.
