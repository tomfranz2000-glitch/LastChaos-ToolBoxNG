# Dimension Gate editor verification

Run on Windows with Docker and the .NET 9 Windows Desktop SDK. From the Toolbox checkout, pass the game checkout containing the Gate migrations and seeds.

```powershell
docker compose -f tests/DimensionGateVerification/compose.yml up -d --wait
try {
    dotnet run --project tests/DimensionGateVerification -c Release -- ..\x64modernizationprototype
} finally {
    docker compose -f tests/DimensionGateVerification/compose.yml down
}
```

The runner connects to the dedicated fixture at `127.0.0.1:33329`. It selects the fixture marker database before rebuilding the two test schemas. MariaDB keeps these schemas on a temporary filesystem.

The checks apply game migrations 0047 and 0048, import all four Gate seeds, and use small NPC, title and zone reference tables. They exercise eligibility checks, spawn slot constraints, reward math, transactional round trips, concurrent writers, and a forced late write failure. Character bests, claimed titles and entry receipts serve as sentinels. An offscreen copy of the real editor drives its pickers, cell edits, saves, validation messages, preview and reload against the same fixture.

Entrance checks exercise the arrival rectangle and its half-unit coordinates, preservation of adjacent zone positions, and both server terrain file formats. The native entrance page also loads and saves through its own controls.
