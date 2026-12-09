# 🎲 Dice Mathsters

A multiplayer math game for grades 3–8, where players roll polyhedral 
dice and build mathematical expressions to hit a target number.

Two products share one game core:

| Product | Platform | Audience |
|---|---|---|
| **Classroom edition** | Blazor web app: Chromebooks for students, web for teachers | Schools, with teacher-run sessions and student progress metrics |
| **Consumer edition** | Godot (Steam and other platforms) | Players at home, with self-running sessions and basic stats |

> **Status:** Core domain library, game session engine and serializable
> session layer complete. Networking and UIs are next.

---

## ✨ Features

- **Recursive descent expression parser** — hand-written tokenizer and 
  AST builder supporting addition, subtraction, multiplication, division,
  exponentiation, negation, and implicit multiplication
- **Configurable validation engine** — flexible rules for dice usage 
  (must use all dice, max uses per die, subset allowed)
- **Difficulty profiles** — swappable profiles controlling target number 
  generation via geometric mean scaling
- **Configurable operations** — each round can restrict which operators 
  are allowed (e.g. addition and subtraction only)
- **EaseOutSine scoring** — near-misses earn meaningful points; scores 
  range from 1–100
- **Single submission pipeline** — one call parses, checks dice usage and 
  operators, evaluates and scores a submission, reporting a categorized 
  reason instead of throwing when the input is bad
- **Server-authoritative design** — dice rolls and target numbers 
  generated server-side; clients reconstruct state from received values
- **Deterministic testing** — `IRandomProvider` abstraction allows fully 
  deterministic dice roll tests without mocking frameworks

---

## 🏗️ Architecture

### Current Repository Structure
```
src/
├── DiceMathsters.Domain/             # Core game logic, no dependencies
├── DiceMathsters.Application/        # Handlers (Facade pattern)
└── DiceMathsters.Desktop/            # Godot 4 C# project (consumer edition)
tests/
├── DiceMathsters.Domain.Tests/       # xUnit tests for Domain
└── DiceMathsters.Application.Tests/  # xUnit tests for Application
tools/
└── DiceMathsters.TestBench/          # Console playground for functional tests
```

### Intended Layered Architecture

The project is being built toward a clean layered architecture:

| Layer | Description | Status |
|---|---|---|
| **Domain** | Core game logic, no external dependencies | ✅ Complete |
| **Application** | Handlers and use cases | 🚧 In Progress |
| **Infrastructure/Services** | Networking, persistence | 🔲 Planned |
| **UI** | Blazor (classroom) and Godot (consumer) clients | 🔲 Planned |

The game session engine will live in the shared core with no networking 
code, so the same engine can run inside a Godot game (host or solo) or 
behind the Blazor server. Each product adds only a thin transport layer.

### Design Patterns in Use

| Pattern | Where |
|---|---|
| **Facade** | Application handlers simplify access to domain subsystems |
| **Strategy** | Swappable `DifficultyProfile` instances |
| **Pipeline / Chain of Responsibility** | Tokenizer → Parser → Evaluator |
| **Composite** | Expression tree (`BinaryMathExpression`, `UnaryMathExpression`, `NegatedMathExpression`) |

---

## 🚀 Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Godot 4.7 .NET edition](https://godotengine.org/) (only to open or run 
  the Godot project; building it needs only the .NET SDK)

### Build
```bash
dotnet build DiceMathsters.slnx
```

### Run Tests
```bash
dotnet test DiceMathsters.slnx
```

Tests also run automatically after each build if using 
xUnit's Visual Studio runner.

---

## ✅ CI

GitHub Actions builds the solution and runs the test suite on every push, 
and on pull requests into `main`.

---

## 🗺️ Roadmap

- [x] Submission pipeline (validate, evaluate and score a submission)
- [x] Game session engine (players, round flow, timing, cumulative scoring);
      see [docs/design/round-flow.md](docs/design/round-flow.md)
- [ ] Classroom edition: Blazor server, teacher dashboard, student UI, 
      progress metrics
- [ ] Consumer edition: Godot client with host/join and solo play

---

## 📄 License

This project is licensed under the [Creative Commons Attribution-NonCommercial 4.0 International License](https://creativecommons.org/licenses/by-nc/4.0/).
© 2026 Nickolas Short — free to view and adapt for non-commercial purposes.