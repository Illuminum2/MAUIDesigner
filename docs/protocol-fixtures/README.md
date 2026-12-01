# Protocol fixtures

Golden messages of the host↔designer protocol (`../PROTOCOL.md`), one JSON object per
line, in canonical form: `null`s omitted, every non-optional field present.

Both implementations parse every line and write it back, and the result must be the same
JSON value (property order and string escaping may differ):

- .NET (`MauiDesigner.Host` `DesignerProtocol`, used by the designer app and the Visual
  Studio extension): `tests/MauiDesigner.Host.Tests/ProtocolFixtureTests.cs`
- Kotlin (Rider plugin `Protocol`): `hosts/rider/src/test/kotlin/dev/mauidesigner/rider/protocol/ProtocolFixturesTest.kt`

Both tests also require that the files use every message type the implementation knows.
When the protocol changes, change these files first.
