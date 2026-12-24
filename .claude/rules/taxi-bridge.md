---
paths:
  - "MSFSBlindAssist/Navigation/TaxiRouter.cs"
  - "MSFSBlindAssist/Navigation/RouteTaxiwaySequence.cs"
  - "tests/MSFSBlindAssist.Tests/TaxiRouterBridgeJoinTests.cs"
  - "tests/MSFSBlindAssist.Tests/TaxiRouterParallelLaneTests.cs"
---
# Taxi router: bridges between cleared taxiways that never meet

Loaded when Claude reads matching code. Background: docs/taxi-guidance.md. Full text of each rule: docs/invariants/taxi-bridge.md.

- [RTE-42] A bridge between cleared taxiways sharing no node joins the next where its leg first meets it (`JoinWhereTheBridgeFirstReaches`, only if `AStarSearchStrict` leads on), never goes out and back or loops at a seam (`AppendBridgeLeg`), and yields to the route as scored where it needs neither (`KeepAsScored`); a named link is said (`LinkClause`). Full: docs/invariants/taxi-bridge.md#rte-42
- [RTE-43] The last cleared taxiway's leg to a stand is left before it changes over another taxiway to a lane of the same name BESIDE the first (`RunsBesideTheLaneLeft`; a junction piece named for the crossing taxiway is none), only where that saves 50 m and a third of the way and meets no more runways; never at the leg's first node. Full: docs/invariants/taxi-bridge.md#rte-43
