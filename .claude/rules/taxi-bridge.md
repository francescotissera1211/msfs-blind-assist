---
paths:
  - "MSFSBlindAssist/Navigation/TaxiRouter.cs"
  - "MSFSBlindAssist/Navigation/RouteTaxiwaySequence.cs"
  - "tests/MSFSBlindAssist.Tests/TaxiRouterBridgeJoinTests.cs"
  - "tests/MSFSBlindAssist.Tests/TaxiRouterCrossingClearanceTests.cs"
---
# Taxi router: junctions and bridges between cleared taxiways

Loaded when Claude reads matching code. Background: docs/taxi-guidance.md. Full text of each rule: docs/invariants/taxi-bridge.md.

- [RTE-42] A bridge between cleared taxiways sharing no node joins the next where its leg first meets it (`JoinWhereTheBridgeFirstReaches`, only if `AStarSearchStrict` leads on), never goes out and back or loops at a seam (`AppendBridgeLeg`), and yields to the route as scored where it needs neither (`KeepAsScored`); a named link is said (`LinkClause`). Full: docs/invariants/taxi-bridge.md#rte-42
- [RTE-46] The junction of two cleared taxiways is scored by the rest of the CLEARANCE, along its taxiways (`DistancesByTheClearance`), from the node the route joins the first at; never by the shortest way to the destination alone, and never one that drops a cleared taxiway the plain pick kept (`FindJunctionByTheClearance`). Full: docs/invariants/taxi-bridge.md#rte-46
- [RTE-47] A last cleared taxiway that runs on past the node the way on leaves it by and meets the DESTINATION runway itself ends the route (`OwnEntryPastTheJunction`), but only where that way on crosses that runway; a way on that stays on this side keeps its route. Full: docs/invariants/taxi-bridge.md#rte-47
