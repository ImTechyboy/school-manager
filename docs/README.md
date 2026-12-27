# Documents

The approved plan. Only the Senior Developer changes these files.

Read `DECISIONS.md` first, then your ticket in `TASK_BOARD.md`. If files disagree, this order wins:
`DECISIONS.md`, `ARCHITECTURE.md`, `SCHEMA.md`, `BUSINESS_RULES.md`, `UI_GUIDE.md`, `TASK_BOARD.md`.
`REQUIREMENTS.md` lists what the app must do and `TEST_PLAN.md` lists the tests. `STAGE1_REAL_PC_CHECKS.md` gives the Product Owner the steps for the Stage 1 tests on real PCs.

## Build and test

Needs the .NET 10 SDK from Microsoft. Run from the repository root.

```
dotnet build SchoolManager.sln
dotnet test --solution SchoolManager.sln
```

The app window opens on Windows only:

```
dotnet run --project src/SchoolManager.Desktop
```

The solution also compiles on Linux.
