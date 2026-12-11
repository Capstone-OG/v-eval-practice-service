# V-Eval-Practice_Service

> Core **Adaptive Learning, Psychometrics (IRT 2PL & BKT), Personalized DAG Roadmap Planning, P-L-A-R Studio, 0/1 Knapsack Score Prescription, SM-2 Mistake Notebook, and Classroom Analytics** microservice for **V-Eval**.

- **Repository**: `https://github.com/Capstone-OG/v-eval-practice-service.git`
- **Default Branch**: `main`

---

## Business Domain

`V-Eval-Practice_Service` orchestrates the entire student learning lifecycle and teacher instructional intelligence:

1. **Diagnostic & V-ACT Mock Examination**:
   - Manages timed exam attempts, auto-grading against authoritative answer keys from `Content_Service`, and psychometric scoring.
   - Separates diagnostic/mock exam scoring (1200-point V-ACT scale) from practice mastery updates so practice drills never corrupt official mock exam history.
2. **Personalized DAG Roadmap Planning**:
   - Projects each student's diagnosed weaknesses onto the curriculum skill DAG.
   - Automatically unlocks entry chapters of each branch and expands priority weak skills with adjacent prerequisite and successor nodes, while enforcing mastery thresholds (`>= 85%`) for dependent skills.
   - Supports a **Teacher / Branch Manager approval workflow** without blocking urgent remediation.
3. **4-Phase P-L-A-R Adaptive Practice Loop**:
   - **Preview**: Short diagnostic warm-up to gauge baseline readiness.
   - **Learn**: Structured theory, worked examples, and common-trap notes (with resilient fallback content when media is absent).
   - **Adaptive Practice (ZPD)**: Selects questions in the student's Zone of Proximal Development and updates skill mastery via **BKT** after every submission.
   - **Reflect**: Metacognitive summary that finalizes stage completion (`StageProgress` with `AttemptNo` supporting full re-study if a skill regresses later).
4. **0/1 Knapsack Score Prescription → P-L-A-R Closed Loop**:
   - Computes an optimal subset of remediation skills maximizing expected V-ACT score gain within the student's remaining study hours.
   - Promoting a prescribed skill **reuses and unlocks** any existing roadmap node (tagging it as a prescription priority without creating duplicates or reverting roadmap approval), and closes the loop upon P-L-A-R completion by recalculating mastery and predicted score.
5. **Mistake Notebook (SM-2) & Classroom Analytics**:
   - Automatically logs wrong answers into an **SM-2** spaced-repetition queue.
   - Aggregates **Class Skill Heatmaps**, pre-computed **Class Heatmap Summaries**, **K-Means Micro-Clustering** (3–5 students sharing weak skills), and separated **Early Warnings** + **Notifications**.

---

## Architecture & Technical Design

Built with **Clean Architecture** and **CQRS (`MediatR`)** over a dedicated PostgreSQL database (`DB3: Practice`):

```text
V-Eval-Practice_Service/
├── V-Eval-Practice_Service.Domain/          # ExamAttempts, LearningProfiles, Roadmaps, StageProgress, ScorePrescriptions, MistakeNotebooks, ClassHeatmaps
├── V-Eval-Practice_Service.Application/     # CQRS handlers, IRT 2PL, BKT, DAG Planner, 0/1 Knapsack, SM-2, K-Means
├── V-Eval-Practice_Service.Infrastructure/  # EF Core 9 (Npgsql), gRPC clients (Content & Identity), AI RAG HTTP/SSE client
├── V-Eval-Practice_Service.API/             # REST controllers, exception middleware, Program.cs
├── V-Eval-Practice_Service.Tests/           # xUnit domain & handler test suite
├── Dockerfile
└── V-Eval-Practice_Service.sln
```

### Core Algorithms & Engineering Patterns

- **IRT 2PL Psychometrics**: Estimates latent student ability ($\theta$) from item difficulty ($b$) and discrimination ($a$) using MAP/Newton-Raphson updates, then maps $\theta$ to predicted V-ACT scores with confidence bounds.
- **Bayesian Knowledge Tracing (BKT)**: Updates posterior mastery probability $P(L_t)$ per skill using slip, guess, and transition parameters during P-L-A-R practice.
- **DAG Guardrails**: Filters curriculum trees strictly to hierarchical textbook leaf skills (`ParentId.HasValue`) and enforces cycle-free prerequisite traversal.
- **0/1 Knapsack Optimization**: Dynamic programming solver balancing estimated study hours (weight) against expected score delta (value) per skill gap.
- **Inter-Service Integration**: Consumes `V-Eval-Content_Service` and `V-Eval-Identity_Service` over **gRPC HTTP/2** for low-latency tree/roster resolution, and proxies Socratic tutoring sessions to `V-Eval-Ai_Engine` RAG over HTTP/SSE.

---

## Tech Stack

- **Framework**: .NET 9, ASP.NET Core Web API, Clean Architecture
- **Application Layer**: MediatR (CQRS), FluentValidation
- **Persistence**: Entity Framework Core 9, `Npgsql`, Supabase PostgreSQL
- **Inter-Service**: gRPC HTTP/2 clients (`Grpc.Net.Client`), HTTP/SSE proxy
- **Testing**: xUnit
