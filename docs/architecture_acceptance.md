# ARCHITECTURE ACCEPTANCE REPORT - V-EVAL PRACTICE SERVICE

## 1. SERVICE OVERVIEW
- **Service Name**: V-Eval Practice Service (Online Examination, Auto-Grading & Competency Tracking).
- **Service Port**: `5261` (Local HTTP) / `5002` (Docker Container).
- **Architectural Paradigm**: 4-Layer Clean Architecture & CQRS Pattern.
- **Role in Core Flow 1**: Step 3 (Diagnostic Exam Submission, Automated Scoring, Micro-telemetry Tracking & Downstream AI Readiness).

---

## 2. SYSTEM ARCHITECTURE & INTER-SERVICE COMMUNICATION

### 2.1 Clean Architecture Layers
1. **Domain Layer**:
   - `ExamSubmission`: Root aggregate capturing `SubmissionId`, `StudentId`, `ExamId`, `TotalScore` (0–30 scale), `TotalCorrect`, `TotalQuestions` (30), `TotalTimeSpentSeconds`, timestamps, and status.
   - `SubmissionAnswer`: Detailed child entity recording `QuestionId`, `SelectedOption`, `IsCorrect`, and `TimeSpentSeconds` for each question item.
   - `IExamSubmissionRepository`: Persistence abstraction.
2. **Application Layer**:
   - **Result Pattern**: Uniform `Result<T>`, `Error`, and `ErrorType` enum aligned across the entire ecosystem.
   - **Pipeline Behavior**: `ValidationBehavior` leveraging FluentValidation to enforce input invariants prior to handler execution.
   - **gRPC Abstractions**: `IIdentityGrpcClient` and `IContentGrpcClient`.
   - **Use Cases (CQRS)**:
     - `SubmitDiagnosticCommand`: Executes auto-grading, micro-telemetry calculation, skill diagnosis, and database persistence.
     - `GetDiagnosticSubmissionByIdQuery`: Fetches granular test results with resilient fallback against legacy/deleted exam IDs.
     - `GetDiagnosticSubmissionsByStudentQuery`: Retrieves student submission history enriched with `Theta0` and `PlacementClass`.
3. **Infrastructure Layer**:
   - **Persistence**: EF Core with Npgsql provider targeting Supabase PostgreSQL schema `practice` (`exam_submissions` and `submission_answers`). Automatic schema migration on startup.
   - **gRPC Clients**: Connects to `Identity Service` (dedicated HTTP/2 port `5156`) and `Content Service` (dedicated HTTP/2 port `5250`). Includes defensive `StatusCode.NotFound` handler in `ContentGrpcClient.GetExamAnswerKeysAsync` to prevent 500 crashes on missing exam keys.
4. **API Layer**:
   - `ApiControllerBase`: Maps `Result<T>` to standard RFC 7807 `ProblemDetails`.
   - `DiagnosticSubmissionsController`: RESTful endpoints adhering to `/api/v1/practice/diagnostic-submissions`.
   - `GlobalExceptionHandlerMiddleware`: Handles unhandled 500 exceptions gracefully.
   - `Swagger UI`: Interactive documentation hosted at `http://localhost:5261/swagger`.

---

## 3. CORE FLOW 1 INTEGRATION (DIAGNOSTIC ASSESSMENT & PLACEMENT)

### 3.1 Flow Execution (Step 3)
1. **Client Submission**: Student posts 30 question answers with individual `time_spent_seconds`.
2. **Inter-Service Verification via Identity gRPC**: Calls `GetStudentProfileSummary` on port 5156 to verify student existence and confirm campus selection (`CampusId`).
3. **Answer Key Retrieval via Content gRPC**: Calls `GetExamAnswerKey` on port 5250 to obtain official keys, competency `SkillId`, and `DifficultyLevel` securely server-to-server.
4. **Automated Scoring & Telemetry Tracking**:
   - Raw score computed on a 0–30 scale (1 point per correct answer).
   - Per-question response time recorded (`time_spent_seconds`).
   - Grouping by `SkillId` to evaluate competency mastery and isolate `WeakSkillIds` (accuracy < 60%).
   - Grouping by `DifficultyLevel` (Easy, Medium, Hard, Very Hard) to profile cognitive performance.
5. **AI Subsystem Integration (Step 4)**:
   - Practice Service dispatches the 30-question diagnostic vector to `AI Engine` (`POST /api/v1/diagnostic/analyze`).
   - Estimates overall ability `` `\theta_0 \in [-3.0, +3.0]` `` (IRT 2PL + MAP).
   - Calculates initial mastery priors `` `P(L_0) \in [0.05, 0.95]` `` for all skills (Logistic Sigmoid), handling missing branch skills via domain-level fallback.
   - Generates multi-domain radar chart coordinates against the student's target score (`800/1200`).
   - Dynamically produces Socratic pedagogical feedback via Gemini.
   - Saves initial mastery priors into `LearningProfiles` (`mastery_score = p_l0`).
6. **Automatic Campus Class Placement (Step 5)**:
   - Evaluates placement tier based on `` `\theta_0` ``: `FOUNDATION` (`` `\theta_0 < -0.5` ``), `ACCELERATION` (`` `-0.5 \le \theta_0 \le 0.5` ``), `BREAKTHROUGH` (`` `\theta_0 > 0.5` ``).
   - Finds or initializes the corresponding class in `Classes` for the student's registered `CampusId`.
   - Records enrollment in `ClassEnrollments` linked to `diagnostic_submission_id`.
   - Returns full response payload with radar coordinates and Socratic guidance in under 2 seconds (Happy Case).

### 3.2 Unhappy Cases Acceptance (Edge Cases & Resilience)
1. **Unhappy Case 1 (Network Disconnection During Exam)**:
   - Backend gracefully accepts submission payloads regardless of delay, computing accurate duration from recorded `time_spent_seconds` per question item.
2. **Unhappy Case 2 (Abandoned Exam & 24-Hour Session Expiration)**:
   - Submissions exceeding 24 hours (`(DateTime.UtcNow - StartedAt).TotalHours > 24` or `TotalTimeSpentSeconds > 86400`) are automatically intercepted.
   - The session is persisted into the database with `Status = "EXPIRED"` and zero score, locking the old test.
   - Returns RFC 7807 validation error `Exam.Expired`, prompting the student to retake a new randomized diagnostic test to protect psychometrics model integrity.
   - Attempts to resubmit locked expired exams are prevented with `Exam.Locked`.
3. **Unhappy Case 3 (Untracked Sub-Skills in Compact Exam)**:
   - Missing sub-skills automatically inherit `P(L_0)` priors derived from their parent domain ability (`theta_domain`), preventing Topo Sort graph calculation failures.

---

## 4. CORE FLOW 2 READINESS (PATH PLANNING & LIVE SESSIONS)

### 4.1 Phase 1 Domain Entities & Database Mappings
1. **`LearningRoadmap`**:
   - Represents the personalized roadmap aggregate for each student, referencing the baseline diagnostic submission (`diagnostic_submission_id`).
   - Tracks milestones progress (`total_milestones`, `completed_milestones`), time-budget pruning status (`is_pruned`, `pruned_reason`), and roadmap lifecycle (`ACTIVE`, `COMPLETED`, `ARCHIVED`).
2. **`RoadmapNode`**:
   - Encapsulates discrete milestones combining three components: theoretical lecture (`material_id`), formative quiz (`quiz_exam_id`), and live interactive session (`live_session_id`).
   - Manages progressive milestone unlocking (`LOCKED`, `IN_PROGRESS`, `COMPLETED`, `SKIPPED_PRUNED`).
3. **`LiveSession` & `LiveSessionAttendance`**:
   - Manages physical campus cohort online Q&A sessions (`meeting_url`).
   - Implements Unhappy Case 3 fallback: records sessions (`recording_url`, `is_recorded = true`) and tracks mandatory makeup quizzes (`makeup_quiz_id`, `is_makeup_quiz_passed = false`) for absent students.

### 4.2 Phase 2 Graph Engine Algorithms
1. **`TarjanCycleDetector`** (`Application/Common/Graph/TarjanCycleDetector.cs`):
   - Implements Tarjan's Strongly Connected Components (SCC) algorithm for cycle detection in skill prerequisite graphs.
   - Returns empty list for valid DAGs; detects multi-node cycles and self-loops.
2. **`PathPruner`** (`Application/Common/Graph/PathPruner.cs`):
   - Implements 3-tier pruning: weight threshold (<5%), mastery threshold (`P(L0) >= 85%`), and focus-concentration for high-value domains.
   - Calculates available vs required time budget and triggers pruning when overloaded.
3. **`TopologicalSorter`** (`Application/Common/Graph/TopologicalSorter.cs`):
   - Implements Kahn's algorithm with pedagogical PriorityQueue multi-criteria scoring.
   - Priority formula: `(1.0 - P(L0)) * 0.5 + Weight * 0.3 + IsWeak * 0.2`.
4. **`MilestoneBinder`** (`Application/Common/Graph/MilestoneBinder.cs`):
   - Converts Topo-sorted skill list into `RoadmapNode` entities with 3-component binding (Video, Quiz, Live).
   - Initializes State Machine: first non-pruned milestone as `IN_PROGRESS`, rest as `LOCKED`.

### 4.3 Phase 3 Implementation (Core Flow 2 Endpoints)
1. **API 1 - Generate Roadmap (`POST /api/v1/practice/roadmaps/generate`)**:
   - Executes 7-step pedagogical optimization integrating Flow 1 diagnostic outputs, Content Service gRPC skill tree, Tarjan cycle verification, 3-tier time pruning, Kahn pedagogical topological sort, and 3-component milestone binding.
   - Implements Domain Grouping (`RoadmapStageDto`) providing structured stages by Competency Domain while maintaining optimal chronological `stepOrder`.
2. **API 2 - Get My Roadmap (`GET /api/v1/practice/roadmaps/my-roadmap`)**:
   - Retrieves active learning roadmap timeline including comprehensive progress metrics (`ProgressPercentage`), domain stages, and sequential node milestones.
3. **API 3 - Get Roadmap Node Detail (`GET /api/v1/practice/roadmaps/nodes/{nodeId}`)**:
   - Retrieves detailed breakdown of an individual milestone encompassing lecture video (`MaterialId`), formative quiz (`QuizExamId`), and live cohort session (`LiveSession` with attendance tracking & makeup quiz status).
   - Enforces student ownership security (`403 Forbidden`).
4. **API 4 - Track Video Progress (`POST /api/v1/practice/roadmaps/nodes/{nodeId}/track-video`)**:
   - Records cumulative lecture watch duration (`WatchedDurationSeconds`, `TotalDurationSeconds`), calculating real-time percentage (`WatchPercentage`).
   - Enforces 80% completion prerequisite rule before student is eligible to unlock formative quiz (`IsQuizEligible = true`).
   - Validates milestone state machine (`LOCKED` and `SKIPPED_PRUNED` states rejected with `400 BadRequest`).
5. **API 5 - Get Milestone Formative Quiz (`GET /api/v1/practice/roadmaps/nodes/{nodeId}/quiz`)**:
   - Inter-service gRPC contract `GetMilestoneQuiz` retrieves 5-10 milestone-aligned questions from Content Service.
   - Enforces prerequisite check: Rejects requests if student has not watched $\ge 80\%$ of theoretical lecture (`IsVideoCompleted = false`).
   - Strict Anti-Cheating Protocol: Strips all correct options (`is_correct`, `correct_option`) and explanations from student payload.
   - Auto-binds and persists `QuizExamId` into `RoadmapNodes` on first access to guarantee consistent re-taking.
6. **API 6 - Submit Milestone Quiz & FSM State Machine Unlock (`POST /api/v1/practice/roadmaps/nodes/{nodeId}/submit-quiz`)**:
   - Automated server-to-server grading via Content Service gRPC `GetExamAnswerKeys` obtaining tamper-proof official answer keys.
   - Creates full audit trail in `ExamSubmissions` (`ExamType = "QUIZ_MILESTONE"`) and `SubmissionAnswers` with individual question performance.
   - Finite State Machine (FSM) Transition:
     - Passing Threshold $\ge 60\%$: Transitions current node from `IN_PROGRESS` to `COMPLETED` (`CompletedAt = UtcNow`), increments roadmap `CompletedMilestones`, and automatically queries next `LOCKED` milestone via `GetNextLockedNodeAsync` to unlock it into `IN_PROGRESS` (`UnlockedAt = UtcNow`).
     - Failing Score $< 60\%$: Milestone remains `IN_PROGRESS`, subsequent nodes stay `LOCKED`, and pedagogical feedback advises lecture review and retake.
7. **API 7 - Submit Makeup Quiz for Absent Cohort Students (`POST /api/v1/practice/roadmaps/nodes/{nodeId}/submit-makeup-quiz`)**:
   - Implements Unhappy Case 3 (Absenteeism Fallback): Targets students marked as `ABSENT` during scheduled cohort Live Q&A sessions.
   - Validates prerequisites: enforces $\ge 80\%$ lecture watch completion and verified `ABSENT` attendance status.
   - Grades makeup quiz (5 questions) server-to-server via Content Service gRPC and creates audit submission (`ExamType = "MAKEUP_QUIZ"`).
   - Milestone Unblocking: When student achieves $\ge 60\%$ (`IsMakeupQuizPassed = true`) AND has passed the formative milestone quiz (`node.IsQuizPassed = true`), the absenteeism block is fully cleared, milestone transitions to `COMPLETED`, and next `LOCKED` milestone transitions to `IN_PROGRESS`.
8. **API 8 - Create Live Q&A Session (`POST /api/v1/practice/live-sessions`)**:
   - Enables Academic Managers to schedule live cohort Q&A sessions linked to campus classes (`Classes`).
   - Automatically binds class teacher (`TeacherId`) if omitted and generates unique room links (`MeetingUrl`).
9. **API 9 - Assign Teacher to Campus Class (`PUT /api/v1/practice/classes/{classId}/assign-teacher`)**:
   - Facilitates cohort teacher assignment and reassignment (`TeacherId`, `AssignedBy`, `AssignedAt`).
10. **API 10 - Get Student Live Q&A Cohort Schedule (`GET /api/v1/practice/live-sessions/my-schedule`)**:
    - Queries active campus enrollment (`ClassEnrollments`) and retrieves upcoming live sessions.
    - Aggregates individual attendance status (`ATTENDED`, `ABSENT`, `NOT_ATTENDED`), recording links, and makeup quiz results.
11. **API 11 - Join Live Session & Arrival Telemetry (`POST /api/v1/practice/live-sessions/{sessionId}/join`)**:
    - Validates session state (rejects cancelled sessions) and supplies live room URL (`MeetingUrl`).
    - Records arrival timestamp (`JoinedAt = UtcNow`) while strictly preserving official attendance grading authority for teachers in API 12.
12. **API 12 - Teacher Attendance Grading (`POST /api/v1/practice/live-sessions/{sessionId}/attendance`)**:
    - Allows teachers to formally grade attendance for class students (`ATTENDED` or `ABSENT`).
    - Upserts `LiveSessionAttendance` records and tracks cohort attendance counts.
13. **API 13 - Teacher Live Schedule & Cohort Monitoring (`GET /api/v1/practice/live-sessions/teacher-schedule`)**:
    - Queries assigned sessions for a teacher (`teacherId`), aggregating cohort enrollment size, attendance counts (`totalAttended`, `totalAbsent`), meeting and recording URLs.
14. **API 14 - Update Live Session Recording (`PUT /api/v1/practice/live-sessions/{sessionId}/recording`)**:
    - Enables teachers to publish session video archive (`RecordingUrl`), marks `IsRecorded = true` and updates session status to `COMPLETED` for absent student review.
15. **API 15 - Teacher / Academic Manager Cancel Live Session (`PUT /api/v1/practice/live-sessions/{sessionId}/cancel`)**:
    - Grants teachers or academic managers the ability to cancel scheduled sessions when an emergency occurs.
    - Preserves data integrity: prevents physical deletion (since sessions are created by Academic Managers and require audit history).
    - Updates `Status` to `CANCELLED` and appends cancellation reason to description.
    - Prevents downstream interactions: cancelled sessions reject student join attempts (API 11), teacher attendance grading (API 12), and recording uploads (API 14).

---

## 5. ACCEPTANCE & VERIFICATION METRICS
- **Diagnostic Assessment & AI Exam Studio Runner UI**: Interactive web runner hosted at `http://localhost:5261/view-diagnostic.html` with KaTeX formula support, interactive Chart.js Radar Chart, multi-scenario Demo Solver, and AI Exam Studio Tab with customizable teacher prompt and Bloom 6 difficulty levels.
- **Database Save Pending & Publishing Flow**: Dedicated button to save generated exam into Supabase PostgreSQL with `IsPublished = false` (Pending Approval), seamlessly published (`IsPublished = true`) on teacher acceptance.
- **Cognitive Taxonomy Standardization**: Standardized difficulty metrics across 6 Revised Bloom's Taxonomy levels (Remembering, Understanding, Applying, Analyzing, Evaluating, Creating).
- **Solution Build**: Compiled cleanly with **0 Warning(s), 0 Error(s)** (`V-Eval-Practice_Service.sln`).
- **Database Schema**: All 4 target tables (`LearningRoadmaps`, `RoadmapNodes`, `LiveSessions`, `LiveSessionAttendance`) mapped in `PracticeDbContext` under `v_eval_practice` schema and provisioned on Supabase PostgreSQL.
- **End-to-End Integration Verification**: Complete automated test script (`e2e_core_flow1.ps1`) verified all 5 steps across 3 microservices (Identity, Content, Practice): **Passed 100%**.
- **REST & gRPC Dual Port Protocol Architecture**:
  - Identity Service: Port 5155 (REST HTTP/1) + Port 5156 (gRPC HTTP/2).
  - Content Service: Port 5249 (REST HTTP/1) + Port 5250 (gRPC HTTP/2).
  - Practice Service: Port 5261 (REST HTTP/1 + Swagger UI).

---

## 6. THEMATIC COHORT ARCHITECTURE (CORE FLOW 2 UPGRADE - STEP 1)
- **Problem Formulation**: Shift from homogeneous administrative cohorting to domain-specialized cohorts (Thematic Cohorts) formed through K-Means clustering over multi-dimensional student vulnerability vectors.
- **Data Model Extensions ([`Class.cs`](../V-Eval-Practice_Service.Domain/Entities/Class.cs))**:
  - `ClassType` (`int`): Discern between Tier-based Administrative Classes (`0`) and Thematic Cohorts (`1`).
  - `DomainId` (`Guid?`): Unique identifier of target educational domain.
  - `DomainCode` (`string?`): Domain identifier (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`).
  - `ClusterIndex` (`int?`): Index of the optimal K-Means cluster cluster centroid producing this thematic cohort.
- **Migration & Verification**:
  - Migration `AddThematicCohortFields` executed cleanly and verified via live Supabase PostgreSQL schema inspection (`class_type`, `cluster_index`, `domain_code`, `domain_id`).
  - Backward compatibility preserved 100% across all existing core flow 1 and core flow 2 handlers.

### 6.2 gRPC Protocol & DTO Chain Serialization (Step 2)
- **gRPC Contract Alignment**: Added `domain_code` to `SkillNode` message in `content.proto`.
- **Client Deserialization**: Extended `SkillTreeNodeDto` in `IContentGrpcClient` and deserialized in `ContentGrpcClient.cs`.
- **DTO Chain Propagation**:
  - `RoadmapNodeSummaryDto`: Includes `DomainCode` for each milestone.
  - `RoadmapStageDto`: Includes `DomainCode` to enable stage-level domain coloring and categorization on Frontend.
  - `RoadmapNodeDetailDto`: Includes `DomainCode` for milestone inspection.
  - `GenerateRoadmapResponseDto`: Transmits `PlacementClass` (`FOUNDATION` / `ACCELERATION` / `BREAKTHROUGH`) alongside structured stages.

### 6.3 Student K-Means Clustering & Adaptive Elbow Method Engine (Step 3)
- **Algorithm Architecture ([`StudentKMeansClusterer.cs`](../V-Eval-Practice_Service.Application/Common/Graph/StudentKMeansClusterer.cs))**:
  - Input: $N$ dynamic students, each represented by a 4-dimensional vector $[\text{DOM\_LANG}, \text{DOM\_MATH}, \text{DOM\_NAT\_SCI}, \text{DOM\_SOC\_SCI}]$ representing domain-aggregated prior knowledge $P(L_0)$.
  - Adaptive Cluster Bounds: Evaluates $K \in [2, K_{\max}]$ where $K_{\max} = \min(8, \max(2, \lfloor N / 3 \rfloor))$ to guarantee pedagogically viable cohort sizes.
  - K-Means++ Seeding: Samples initial centroids proportionally to squared Euclidean distance $D(x)^2$, circumventing degenerate local minima.
  - Lloyd's Iterative Optimization: Executes iterative nearest-centroid assignment and vector mean updates until convergence with empty-cluster recovery.
  - Geometric Elbow Method: Computes within-cluster sum of squares (WCSS) and identifies the optimal inflection point via maximum perpendicular chord distance.
  - Centroid Pedagogical Profiling: Automatically deduces prominent vulnerability domains (scores $< 0.60$), maps `TargetDomainId` and generates tailored cohort titles (e.g., *"Chuyên đề: Trọng điểm Toán - Logic"*).
- **Verification**: Verified with 45-student heterogeneous dataset; automatically isolated $K = 4$ optimal cohorts with WCSS sharp drop from 4.2867 to 0.1173.

### 6.4 Thematic Cohort Formation & Auto-Cluster API (Step 4)
- **API Specification**: `POST /api/practice/classes/auto-cluster`
  - Request: `AutoClusterThematicClassesRequestDto` (`CampusId`, `Grade`, `MaxCohortCapacity`).
  - Response: `AutoClusterThematicClassesResponseDto` (`TotalStudentsProcessed`, `OptimalK`, `ClassesCreated`).
- **Orchestration Pipeline (`AutoClusterThematicClassesCommandHandler`)**:
  1. Retrieve enrolled student IDs within campus (`GetEnrolledStudentIdsByCampusIdAsync`).
  2. Batch load multi-dimensional student skill priors (`LearningProfiles`) across all cohort students.
  3. Query Content Service gRPC `GetSkillsTree` to map granular skills to top-level domains (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`).
  7. Enroll students into their respective thematic classes in `ClassEnrollments`.

### 6.5 Thematic Cohort Milestone LiveSession Binding (Step 5)
- **Domain-Specialized Interactive Binding**: Overcomes the previous limitation of attaching a single static administrative live session across all milestones.
- **Repository Abstraction (`GetUpcomingThematicLiveSessionsAsync`)**:
  - Implements a resilient 3-tier lookup hierarchy:
    1. *Individual Thematic Tier*: Queries scheduled live sessions (`SCHEDULED`) for thematic classes (`ClassType = 1`) that the individual student is currently enrolled in, keyed by `DomainCode`.
    2. *Campus Thematic Tier*: In cases where the student is not yet enrolled across all 4 knowledge domains, inspects campus-wide thematic cohorts (`CampusId`) for matching domain sessions.
    3. *Administrative Cohort Fallback*: Falls back to the baseline tier class (`ClassType = 0`) session via the `"DEFAULT"` fallback key.
- **Handler Integration (`GenerateRoadmapCommandHandler`)**:
  - Evaluates `SkillTreeNodeDto.DomainCode` for each milestone during Kahn Topological Sort output binding.
  - Binds the precise domain-specific interactive session `LiveSessionId` (e.g., Mathematics chặng $\rightarrow$ Math Live Session, Language chặng $\rightarrow$ Language Live Session).

### 6.6 Multi-Class Enrollment & Schedule Aggregation (Step 6)
- **Problem Resolution**: Following K-Means thematic clustering, students belong concurrently to an administrative placement class (`ClassType = 0`) and one or more thematic vulnerability cohorts (`ClassType = 1`).
- **Repository Upgrade (`LiveSessionRepository.GetUpcomingSessionsForStudentAsync`)**:
  - Replaced single-record selection (`FirstOrDefaultAsync`) with multi-class aggregation: queries all active enrollments for `studentId` (`e.Status == "ENROLLED"`), yielding `classIds`.
  - Dispatches an aggregated query across all classes via `classIds.Contains(s.ClassId)` ordered chronologically.
- **DTO Model Enhancements (`LiveSessionScheduleItemDto`)**:
  - Exposed `ClassId`, `ClassName`, and `DomainCode` (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`) for each scheduled session, empowering students to readily distinguish domain live lectures from general cohort meetings.

---

## 7. CORE FLOW 3 ARCHITECTURE: ADAPTIVE PRACTICE (P-L-A-R) & STAGE INITIALIZATION

### 7.1 P-L-A-R State Machine & Domain Entities
- **Aggregate Entity (`StageProgress`)**:
  - Models the execution life cycle of an individual milestone via 4 deterministic phases: `PREVIEW`, `LEARN`, `APPLY`, and `REFLECT`.
  - Persists real-time pedagogical tracking telemetry: `VideoWatchPercentage`, BKT state variable `BktMasteryPlt` (default `0.1000`), consecutive hard successes `ConsecutiveAdvancedCorrect`, consecutive failures `ConsecutiveIncorrect`, and milestone status `Status` (`IN_PROGRESS`, `REMEDIAL_REQUIRED`, `COMPLETED`).
- **Child Entity (`AdaptiveQuizAttempt`)**:
  - Micro-telemetry audit trail of every item answered during the `APPLY` phase.
  - Captures IRT 2PL item characteristics (`ItemDifficultyB`, `ItemDiscriminationA`), `TimeSpentSeconds`, rapid guess penalty flag `IsLuckyGuess`, and Bayesian updates (`PriorPlt`, `PosteriorPlt`).
- **Persistence Abstraction**:
  - Registered `IStageProgressRepository` and `StageProgressRepository` with EF Core cascading navigation properties to `RoadmapNodes` and `AdaptiveAttempts`.

### 7.2 Stage Initialization API Specification (API 1)
- **Endpoint**: `POST /api/practice/stages/{roadmapNodeId}/start`
  - Route: Clean REST path without `v1` version prefix (`[Route("api/practice/stages")]`).
  - Request: `StartStageRequestDto` (`StudentId`).
  - Response: `StartStageResponseDto` (`StageProgressId`, `RoadmapNodeId`, `SkillId`, `CurrentStep`, `Status`, `BktMasteryPlt`, `PreviewQuestions`).
- **Orchestration Pipeline (`StartStageCommandHandler`)**:
  1. Validates milestone existence in `RoadmapNodes` via `ILearningRoadmapRepository.GetNodeByIdAsync`.
  2. Idempotently locates existing `StageProgress` or provisions a new record initialized at `PREVIEW` phase with `BktMasteryPlt = 0.1000`.
  3. Preloads 3 prerequisite Quick Check items from Content Service via gRPC `GetMilestoneQuizAsync` (`questionCount = 3`) with resilient local fallback for zero-downtime offline execution.

### 7.3 Preview Quick Check Evaluation & Phase Transition API Specification (API 2)
- **Endpoint**: `POST /api/practice/stages/{stageProgressId}/preview-submit`
  - Route: Clean REST path without `v1` version prefix (`[HttpPost("{stageProgressId:guid}/preview-submit")]`).
  - Request: `SubmitPreviewRequestDto` (`StudentId`, `Answers` list containing `QuestionId`, `SelectedOption`, `TimeSpentSeconds`).
  - Response: `SubmitPreviewResponseDto` (`StageProgressId`, `CurrentStep`, `TotalCorrect`, `TotalQuestions`, `FeedbackMessage`).
- **Orchestration Pipeline (`SubmitPreviewCommandHandler`)**:
  1. Verifies existing `StageProgress` via `IStageProgressRepository.GetByIdAsync` and validates ownership (`StudentId`).
  2. Enforces state machine invariant: `CurrentStep == "PREVIEW"` (rejects invalid transitions if already in `LEARN`, `APPLY`, or `REFLECT`).
  3. Fetches official answer keys from Content Service via gRPC `GetExamAnswerKey` or verifies against preloaded keys.
  4. Automatically transitions stage state machine to phase 2: `CurrentStep = "LEARN"`, unlocking theoretical materials and lecture videos.
  5. Dynamically generates pedagogical feedback based on score (e.g. 3/3: Excellent baseline readiness; < 3: Recommended careful video review in LEARN phase).

### 7.4 Lecture Video Telemetry & Adaptive Practice Unlock API Specification (API 3)
- **Endpoint**: `POST /api/practice/stages/{stageProgressId}/track-video`
  - Route: Clean REST path without `v1` version prefix (`[HttpPost("{stageProgressId:guid}/track-video")]`).
  - Request: `TrackVideoRequestDto` (`StudentId`, `WatchedSeconds`, `TotalSeconds`).
  - Response: `TrackVideoResponseDto` (`StageProgressId`, `CurrentStep`, `VideoWatchPercentage`, `IsCompletedLearn`, `NextAction`, `Message`).
- **Orchestration Pipeline (`TrackVideoCommandHandler`)**:
  1. Locates `StageProgress` record and verifies student ownership (`progress.StudentId == request.StudentId`).
  2. Computes progressive watch percentage `` `\text{percentage} = \min(100.0, \frac{\text{WatchedSeconds}}{\text{TotalSeconds}} \times 100)` `` monotonically (`Math.Max(progress.VideoWatchPercentage, percentage)`).
  3. State Machine transition: When `` `\text{VideoWatchPercentage} \ge 80.0\%` `` and current state is `LEARN`, transitions `CurrentStep` to `APPLY`.
  4. Cross-aggregate synchronization: Automatically updates `RoadmapNode` navigation entity (`IsVideoCompleted = true`, `VideoWatchedSeconds`, `VideoTotalSeconds`), ensuring consistent roadmap timeline progression.
  5. Returns guidance metadata (`NextAction = "START_ADAPTIVE_PRACTICE"`).

### 7.5 Adaptive ZPD Question Selection Engine API Specification (API 4)
- **Endpoint**: `GET /api/practice/stages/{stageProgressId}/next-question`
  - Route: Clean REST path without `v1` version prefix (`[HttpGet("{stageProgressId:guid}/next-question")]`).
  - Response: `NextQuestionResponseDto` (`StageProgressId`, `CurrentStep`, `Status`, `CurrentMasteryPlt`, `AttemptOrder`, `IsFinished`, `Message`, `QuestionId`, `Content`, `Options`, `DifficultyLevel`, `ItemDifficultyB`, `ItemDiscriminationA`, `SkillId`, `SkillName`).
- **Adaptive Engine Architecture (`ZpdQuestionSelector.cs`)**:
  1. **Logit Transformation**: Maps BKT mastery prior `` `P(L_t) \in [0.05, 0.95]` `` to psychometric latent trait `` `\theta = \ln(\frac{P(L_t)}{1 - P(L_t)}) \in [-2.5, +2.5]` ``.
  2. **IRT 2PL Probability Function**: Computes `` `P(X=1 \mid \theta, a, b) = \frac{1}{1 + e^{-1.7 \cdot a \cdot (\theta - b)}}` `` for every unattempted item.
  3. **3-Tier Pedagogical ZPD Filter**:
     - *Tier 1 (Ideal ZPD)*: Filters items within target zone `` `P \in [0.60, 0.75]` ``, sorting by proximity to zone center `` `0.675` ``.
     - *Tier 2 (Relaxed ZPD Fallback)*: Expands selection band to `` `P \in [0.50, 0.85]` `` when item bank is sparse.
     - *Tier 3 (Nearest Neighbor Fallback)*: Selects candidate item with minimum absolute delta `` `|P - 0.675|` ``.
  4. **Security & State Validation**: Completely suppresses correct answer flags in client payloads; gracefully yields `IsFinished = true` if student already achieved mastery or has triggered the 3-consecutive-failure remedial gate (`Status == "REMEDIAL_REQUIRED"`).

### 7.6 Bayesian Knowledge Tracing & Adaptive Item Submission API Specification (API 5)
- **Endpoint**: `POST /api/practice/stages/{stageProgressId}/submit-answer`
  - Route: Clean REST path without `v1` version prefix (`[HttpPost("{stageProgressId:guid}/submit-answer")]`).
  - Request: `SubmitAnswerRequestDto` (`StudentId`, `QuestionId`, `SelectedOption`, `TimeSpentSeconds`, `PatternId`).
  - Response: `SubmitAnswerResponseDto` (`StageProgressId`, `QuestionId`, `IsCorrect`, `CorrectOption`, `PriorPlt`, `PosteriorPlt`, `IsLuckyGuess`, `CurrentStep`, `Status`, `ConsecutiveAdvancedCorrect`, `ConsecutiveIncorrect`, `IsMasteryAchieved`, `IsRemedialTriggered`, `FeedbackMessage`, `NextAction`).
- **Pedagogical Engine Architecture (`BktEngine.cs`)**:
  1. **Lucky Guess Penalty**: If answer is correct but response time `` `t < 5\text{s}` `` on higher-order item (`` `b \ge 0.50` ``), parameter `` `P(G)` `` spikes from 0.25 to 0.60, preventing inflated mastery scores.
  2. **Bayesian Posterior Update**: Computes `` `P(L_t \mid obs)` `` via standard conditional probability and updates knowledge transition `` `P(L_{t+1}) = P(L_t \mid obs) + (1 - P(L_t \mid obs)) \cdot P(T)` `` with `` `P(T) = 0.15` `` and `` `P(S) = 0.10` ``.
  3. **Rule BR-01 (Mastery Gate)**: When `` `P(L_t) \ge 0.85` `` and student demonstrates mastery over 2 consecutive advanced items (`` `ConsecutiveAdvancedCorrect \ge 2` ``), transitions state machine to `REFLECT`.
  4. **Rule BR-03 (Remedial Gate)**: When student incurs 3 consecutive errors (`` `ConsecutiveIncorrect \ge 3` ``), halts adaptive item delivery and locks stage into `Status = "REMEDIAL_REQUIRED"`.

### 7.7 Metacognitive Reflection & Milestone Completion API Specification (API 6)
- **Endpoint**: `POST /api/practice/stages/{stageProgressId}/reflect-complete`
  - Route: Clean REST path without `v1` version prefix (`[HttpPost("{stageProgressId:guid}/reflect-complete")]`).
  - Request: `ReflectCompleteRequestDto` (`StudentId`, `ConfidenceRating`, `LearnedSummary`, `MistakeNotes`).
  - Response: `ReflectCompleteResponseDto` (`StageProgressId`, `RoadmapNodeId`, `Status`, `ConfidenceRating`, `FinalMasteryPlt`, `NextUnlockedNodeId`, `Message`).
- **Cross-Aggregate Orchestration Pipeline (`ReflectCompleteCommandHandler`)**:
  1. Verifies stage progress eligibility (must be in `REFLECT` phase or `` `P(L_t) \ge 0.80` ``).
  2. Finalizes aggregate milestone: marks `StageProgress.Status = "COMPLETED"`.
  3. Synchronizes Roadmap aggregate: updates `RoadmapNode.Status = "COMPLETED"`, sets `QuizScore = P(L_t) * 10.0`, `IsQuizPassed = true`, `CompletedAt = UtcNow`.
  4. Automatic Milestone Unlocking: Locates immediate successor milestone in graph order via `ILearningRoadmapRepository.GetNextLockedNodeAsync` and unlocks it (`Status = "IN_PROGRESS"`).

---

## 8. CORE FLOW 3 - MODULE 2: MISTAKE NOTEBOOK & SPACED REPETITION ENGINE (SM-2)

### 8.1 Domain Aggregate & Schema Design (`practice.MistakeNotebooks`)
- **Table Definition**: `v_eval_practice."MistakeNotebooks"`
  - `id`: UUID Primary Key.
  - `student_id`: UUID, foreign ownership key.
  - `question_id`: UUID, original mistaken question.
  - `skill_id`: UUID, competency domain identifier.
  - `pattern_id`: VARCHAR(100), pedagogical problem pattern (e.g. `PATTERN_DERIVATIVE_01`).
  - `cognitive_error_tag`: VARCHAR(50), pedagogical error categorization (`CARELESS`, `MISREAD_QUESTION`, `MISSING_CONCEPT`).
  - `student_notes`: TEXT, metacognitive self-reflection notes.
  - `next_review_date`: DATE NOT NULL, next scheduled review timestamp (UTC).
  - `review_count`: INT, total review attempts.
  - `consecutive_correct_reviews`: INT, consecutive streak of correct reviews.
  - `interval_days`: INT, current interval spacing (1, 3, 7+ days).
  - `ease_factor`: DOUBLE PRECISION, SuperMemo-2 ease factor (default 2.50).
  - `is_mastered`: BOOLEAN, mastery flag set upon 3 consecutive successful reviews.
  - `last_reviewed_at`: TIMESTAMP WITH TIME ZONE.
  - `created_at`, `updated_at`: Standard temporal audit columns.
- **Index**: `idx_mistake_notebook_daily_review` on `(student_id, next_review_date, is_mastered)` for $O(\log N)$ review queries.

### 8.2 Pedagogical Rule BR-15: Automated Error Capture
- Implemented in `SubmitAnswerCommandHandler.cs`:
  - When an adaptive question attempt at the `APPLY` step produces `isCorrect == false`, the engine automatically intercepts the event.
  - Verifies whether an entry for `(StudentId, QuestionId)` already exists. If absent, an entry is persisted with `NextReviewDate = Tomorrow` (UTC), `ConsecutiveCorrectReviews = 0`, and `IntervalDays = 1`.

### 8.3 SuperMemo-2 (SM-2) Spaced Repetition Mathematical Model
- Implemented in `SpacedRepetitionCalculator.cs`:
  - **Repetition 1 (Correct)**: `` `Interval_1 = 1` `` day, `` `Consecutive = 1` ``.
  - **Repetition 2 (Correct)**: `` `Interval_2 = 3` `` days, `` `Consecutive = 2` ``.
  - **Repetition `` `n \ge 3` `` (Correct)**:
    - `` `Interval_n = \text{round}(Interval_{n-1} \times EaseFactor)` `` days.
    - If `` `Consecutive \ge 3` ``: sets `` `IsMastered = true` ``, permanently retiring the knowledge gap.
  - **Incorrect Review**:
    - Resets `` `Consecutive = 0` ``, resets `` `Interval = 1` `` day.
    - Adjusts ease factor downwards: `` `EaseFactor = \max(1.30, EaseFactor - 0.20)` ``.

### 8.4 Module 2 RESTful Endpoints (`MistakesController`)
1. **`GET /api/practice/mistakes`**:
   - Paginated mistake list with filters (`skillId`, `isMastered`).
   - Computes statistical summary: `totalCount`, `masteredCount`, and `unmasteredCount`.
2. **`GET /api/practice/mistakes/daily-review`**:
   - Queries due review items: `` `next_review_date \le \text{TargetDate} \land \neg is\_mastered` ``.
   - Enriches candidates with Isomorphic Variant questions fetched dynamically from Content Service via gRPC.
3. **`POST /api/practice/mistakes/{id}/tag-error`**:
   - Enables metacognitive self-diagnosis (`CARELESS`, `MISREAD_QUESTION`, `MISSING_CONCEPT`).
   - Validates input with FluentValidation and records personal student notes.
4. **`POST /api/practice/mistakes/{id}/review-submit`**:
   - Validates student answer against variant key, updates SM-2 repetition schedule, and yields next review date.

---

## 9. DYNAMIC CONTENT SERVICE INTEGRATION FOR REMEDIAL NODES (BR-03)

### 9.1 Zero-Hardcoding Content Resolution Architecture
- Remedial questions and their verification keys are completely decoupled from static application code.
- **Dynamic Retrieval (`GetRemedialPackageQueryHandler`)**:
  - Connects to `Content Service` via gRPC HTTP/2 port `5250` (`GetMilestoneQuizAsync`).
  - Filters out previously attempted questions (`attemptedQuestionIds`) based on student's `AdaptiveQuizAttempt` history to prevent rote memorization and answer retention.
  - Dynamically packages the easiest foundational questions ($b < 0.0$, Bloom levels: Remember / Understand).
- **Dynamic Grading & Resolution (`SubmitRemedialCommandHandler`)**:
  - Queries question details and options via `GetQuestionDetailAsync` in `Content Service`.
  - Determines correct option from `Options.FirstOrDefault(o => o.IsCorrect)` and fetches authoritative pedagogical explanation (`Explanation`).
  - Fully eliminates static Guid lookup tables.
- **Concurrency & State Management**:
  - Employs dedicated repository insertion (`_stageProgressRepository.AddAttemptAsync`) preventing EF Core from erroneously marking new attempts as modified in navigation graphs.
  - Requires 100% correct answers (3/3) to transition status back to `IN_PROGRESS` and resume the `APPLY` step.

---

## 10. STRATEGIC MIGRATION: TRANSITION TO OFFLINE DELIVERY & RETIREMENT OF LIVESTREAM APIS

### 10.1 Strategic Rationale
- The educational delivery model transitions from real-time online video streaming to dedicated offline campus lectures and in-person mentorship.
- Real-time online streaming endpoints (`/api/practice/live-sessions`) are formally decommissioned to eliminate dead code and prevent operational overhead.

### 10.2 Decommissioned Components
1. **API Layer**: `LiveSessionsController.cs` and all 7 associated endpoints (`POST /live-sessions`, `GET /my-schedule`, `POST /{sessionId}/join`, `POST /{sessionId}/attendance`, `GET /teacher-schedule`, `PUT /{sessionId}/recording`, `PUT /{sessionId}/cancel`) have been completely removed.
2. **Application Layer**: Cleaned all CQRS commands, queries, and DTOs within `Features/LiveSessions`.
3. **Repository Decoupling**: Refactored `AssignTeacherCommandHandler` to depend on `IClassEnrollmentRepository` rather than `ILiveSessionRepository`. Fully removed `ILiveSessionRepository` and `LiveSessionRepository`.

---

## 11. CORE FLOW 2 UPGRADE: OFFLINE COHORT CAPACITY ENFORCEMENT & MICRO STUDY GROUPING (3 - 5 STUDENTS)

### 11.1 20-Student Cohort Capacity Enforcement & Auto-Incrementing Class Numbering
- **Pedagogical Rationale**: Offline classroom delivery demands bounded cohort sizes to ensure close academic monitoring. A cap of 20 students represents the golden ratio for intensive offline coaching.
- **Implementation (`ClassEnrollmentRepository.EnrollStudentAsync`)**:
  - Imposes strict capacity ceiling `MaxClassCapacity = 20`.
  - Queries active placement cohorts matching the student's assigned ability tier (`FOUNDATION`, `ACCELERATION`, `BREAKTHROUGH`).
  - Computes active enrollment count per cohort (`e.Status == "ENROLLED"`).
  - Automatically provisions new classes when existing cohorts reach 20 students, naming them deterministically with two-digit increments (e.g., `Lớp Nền tảng (Foundation) 01 - Cơ sở Quận 9`, `Lớp Nền tảng (Foundation) 02 - Cơ sở Quận 9`).

### 11.2 Domain Entities & Relational Schema for Micro Study Groups
- **`ClassGroup` Entity**: Represents a micro study group within an offline cohort.
  - Properties: `GroupId`, `ClassId`, `GroupName`, `FocusArea`, `CommonWeakSkillIds`, `RecommendedWorksheetTitle`, `AssignedWorksheetId`, `AssignedWorksheetTitle`, `WorksheetAssignedAt`, `CreatedAt`.
  - Navigation: Belongs to `Class` with cascade deletion; owns multiple `Members` (`ClassGroupMember`).
- **`ClassGroupMember` Entity**: Bridges individual students to their micro-group.
  - Properties: `GroupMemberId`, `GroupId`, `StudentId`, `JoinedAt`.
- **Database Bootstrapping**: Registered in `PracticeDbContext` and bootstrapped via SQL DDL in `Program.cs` under tables `"ClassGroups"` and `"ClassGroupMembers"`.

### 11.3 Constrained Homogeneous Micro-Clustering Engine (`ClassMicroClusterer.cs`)
- **Strict Size Constraint**: Guarantees that every generated micro-group strictly satisfies `` `3 \le \text{Size} \le 5` ``.
- **Mathematical Partitioning**:
  - Valid group count range: `` `\lceil N / 5.0 \rceil \le M \le \lfloor N / 3.0 \rfloor` ``.
  - Resolves target group sizes `` `\text{baseSize} = \lfloor N / M \rfloor` `` with remainder distributed across the first `` `N \bmod M` `` groups.
- **Homogeneous Deficiency Matching**:
  - Encodes student knowledge states via 4-domain vectors combined with granular skill mastery priors (`LearningProfiles.MasteryScore`).
  - Initializes $M$ centroids using K-Means++ and applies a capacitated greedy matching algorithm to group students possessing similar knowledge gaps at the same study table.
  - Profiling: Detects shared deficiency skills (`` `\text{MasteryScore} < 0.60` ``), names the group accordingly (e.g., `"Nhóm 01 - Bàn trọng tâm: [Skill Name]"`), and recommends targeted adaptive worksheets.

### 11.4 REST API Specifications for In-Class Micro-Grouping
1. **Auto-Partition Endpoint**: `POST /api/practice/classes/{classId}/micro-groups/auto-partition`
   - Request: `AutoPartitionMicroGroupsRequestDto` (`PreferredGroupSize`: optional, default 4).
   - Response: `AutoPartitionMicroGroupsResponseDto` (`ClassId`, `ClassName`, `TotalStudents`, `TotalGroups`, `Groups`).
2. **Class Group Roster Query Endpoint**: `GET /api/practice/classes/{classId}/micro-groups`
   - Response: `List<ClassMicroGroupDto>` detailing table layout, member rosters, common weak skills, and assigned worksheets.
3. **Adaptive Worksheet Assignment Endpoint**: `POST /api/practice/classes/{classId}/micro-groups/{groupId}/assign-worksheet`
   - Request: `AssignWorksheetRequestDto` (`WorksheetId`, `WorksheetTitle`).
   - Response: `AssignWorksheetResponseDto` confirming targeted worksheet distribution to table members.
### 11.5 Student Skill Profile Encoding & Integration with Content Service API 19
- **Profile Representation (`StudentSkillProfileItem`)**:
  - `DomainFeatures` (`double[4]`): Macro 4-domain vector representing overall student strength across `[Lang, Math, NatSci, SocSci]`. Used in K-Means distance calculations to place students in compatible learning contexts.
  - `SkillScores` (`Dictionary<Guid, double>`): Micro-level granular mastery scores per competency node from `LearningProfiles.MasteryScore`.
  - **Weak Skill Identification**: Skills where `` `MasteryScore < 0.60` `` across a majority of group members are aggregated into `CommonWeakSkillIds`.
- **Automated Worksheet Generation Handshake with Content Service API 19 (Completed)**:
  - When teacher submits `POST /api/practice/classes/{classId}/micro-groups/{groupId}/assign-worksheet` with empty or omitted `WorksheetId`:
  - `AssignGroupWorksheetCommandHandler` extracts `CommonWeakSkillIds` from the `ClassGroup` record.
  - The handler invokes Content Service via `IContentHttpClient` (`POST /api/content/exams/quiz`), passing the target skill IDs and requesting 5 Bloom L1-L3 questions.
  - Content Service dynamically packages an on-the-fly `MockExam` (`ExamCategory = "QUIZ"`), stores linked `ExamQuestion` items, and returns the generated `ExamId` and `Title`.
  - Practice Service registers the `ExamId` as `AssignedWorksheetId` and assigns it directly to all members of the micro-group.

---

## 12. CORE FLOW 3 (MODULE 3) - PROCTORED MOCK EXAM & ACADEMIC INTEGRITY MONITORING

### 12.1 Relational Schema & Persistence Architecture
- **Reuse of `ExamSubmission`**: Avoids duplicate submission tables by adopting unified classification via `ExamType = "MOCK_EXAM"`.
- **Integrity Tracking Fields**:
  - `TabDepartureCount`: Quantifies student tab / window switches away from fullscreen mode.
  - `IntegrityStatus`: Flagged as `NORMAL` or escalated to `FLAGGED_FOR_REVIEW` when violations exceed threshold (>3 departures).
  - `MentorVerdict`: Workflow authorization status (`PENDING`, `APPROVED`, `DISQUALIFIED`).
  - `MentorNotes`: Mentor justification notes.
- **`ProctoringSnapshot` Entity**:
  - Captures periodic / randomized webcam audit frames (`Id`, `SubmissionId`, `SnapshotUrl`, `CapturedAt`, `FaceDetected`).
  - Cascades on deletion with `ExamSubmission`.

### 12.2 API 1: Start Mock Exam Session (`POST /api/practice/mock-exams/{examId}/start`)
- **Execution Pipeline**:
  1. Validates input parameters (`ExamId`, `StudentId`).
  2. Queries active uncompleted attempts for resuming valid sessions.
  3. Integrates with Content Service via gRPC (`GetMilestoneQuizAsync`) to load 120 secure test items with hidden answer keys.
  4. Enforces graceful fallback generation when external gRPC is unavailable.
  5. Initializes `ExamSubmission` with 150-minute countdown (9,000 seconds), `ExamType = "MOCK_EXAM"`, and default `NORMAL` integrity status.

### 12.3 API 2: Log Tab Departure & Academic Integrity Flagging (`POST /api/practice/mock-exams/{submissionId}/log-tab-departure`)
- **Execution Pipeline**:
  1. Validates that the targeted exam submission exists and remains in `IN_PROGRESS` status.
  2. Increments `TabDepartureCount` on every window blur / tab switch / fullscreen exit.
  3. Enforces Business Rule BR-20: When `TabDepartureCount > 3`, dynamically updates `IntegrityStatus` to `FLAGGED_FOR_REVIEW`.
  4. Returns real-time warning feedback and timestamped audit logs.

### 12.4 API 3: Upload Random Proctoring Snapshot (`POST /api/practice/mock-exams/{submissionId}/upload-snapshot`)
- **Execution Pipeline**:
  1. Validates that the targeted exam submission exists and remains in `IN_PROGRESS` status.
  2. Persists timestamped webcam frame metadata into `ProctoringSnapshots` table (`SnapshotUrl`, `CapturedAt = UtcNow`, `FaceDetected`).
  3. Records anomaly warnings if `FaceDetected` is false (absence or occlusion).
  4. Yields total accumulated snapshots count for student verification.

### 12.5 API 4: Submit Mock Exam, Grade & Integrity Routing (`POST /api/practice/mock-exams/{submissionId}/submit`)
- **Execution Pipeline**:
  1. Validates that the targeted exam submission exists and remains in `IN_PROGRESS` status.
  2. Fetches official answer keys from Content Service via gRPC `GetExamAnswerKeysAsync`, supporting resilient fallback grading in isolated local testing.
  3. Evaluates correctness for each question item, computes total score (120 questions x 10 = 1200 points scale), and logs granular answers into `SubmissionAnswers`.
  4. Applies Proctoring Integrity Policy (BR-20): If flagged (`IntegrityStatus == "FLAGGED_FOR_REVIEW"` or `TabDepartureCount > 3`), sets `Status = "UNDER_REVIEW"` and `MentorVerdict = "PENDING"` for mentor verification; otherwise marks `Status = "COMPLETED"` and `MentorVerdict = "APPROVED"`.
  5. Core Flow 3 Closed-Loop Integration: Automatically injects incorrect answers into the student's personal `MistakeNotebook` with `NextReviewDate = Tomorrow` for spaced repetition (SM-2).
  6. Core Flow 2 Feedback Loop: Aggregates skill-level performance and updates `LearningProfiles` (`UpsertSkillPriorsAsync`) to inform downstream micro-group re-clustering (3-5 students) for next week's offline classes.

### 12.6 API 5: Retrieve Mock Exam Details & Visual Audit Trail (`GET /api/practice/mock-exams/{submissionId}`)
- **Execution Pipeline**:
  1. Validates that the targeted exam submission exists.
  2. Eagerly loads relational aggregates including `SubmissionAnswers` and `ProctoringSnapshots` via `IMockExamRepository.GetByIdWithDetailsAsync`.
  3. Returns high-level scores, integrity telemetry (`TabDepartureCount`, `IntegrityStatus`), and mentor review decisions (`MentorVerdict`, `MentorNotes`).
  4. Exposes chronological webcam visual audit trail (`CapturedAt` ascending order) with facial presence verification indicators (`FaceDetected`) for mentor inspection.
  5. Outputs granular item-by-item student selections and correctness evaluations.

### 12.7 API 6: Mentor Review & Academic Integrity Verdict (`PATCH /api/practice/mock-exams/{submissionId}/mentor-review`)
- **Execution Pipeline**:
  1. Validates that the targeted exam submission exists and has transitioned out of active student testing (`Status != "IN_PROGRESS"`).
  2. Enforces strict input validation: `Verdict` must be either `APPROVED` or `DISQUALIFIED`. If `DISQUALIFIED`, `Notes` is strictly required.
  3. Under `APPROVED` verdict: Updates `Status = "COMPLETED"`, resets suspicious flag to `IntegrityStatus = "NORMAL"`, and legitimizes the earned `TotalScore`.
  4. Under `DISQUALIFIED` verdict: Updates `Status = "DISQUALIFIED"`, voids academic credentials by zeroing out `TotalScore = 0` and `TotalCorrect = 0`.
  5. Persists mentor review rationale into `MentorNotes` and timestamps the decision for audit traceability.

---

## 13. CORE FLOW 4 — GRAPH-RAG SOCRATIC AI TUTOR INTEGRATION ACCEPTANCE (PHASES 5 & 6)

### 13.1 Architecture Overview
- **Inter-Service Role**: Acts as the student-facing gateway and streaming proxy bridge between client web/mobile applications and the downstream Python FastAPI AI Tutor engine (`rag-service` on port 8000).
- **Core Principles**:
  - Zero-blocking streaming: tokens emitted by the Python Socratic engine are piped instantaneously to students via Server-Sent Events (SSE).
  - High resilience: network timeouts, model outages, or rate-limit violations trigger structured pedagogical fallbacks synthesized from Knowledge Graph theorems, preventing broken student sessions.
  - Strict abuse defense: enforces ASP.NET Core 9 Rate Limiting with strict per-student token quotas.

### 13.2 Component Specifications
1. **Application Interface (`IAiTutorClient`)**:
   - `StreamSocraticGuidanceAsync(SocraticAskRequestPayload, CancellationToken)`: Yields asynchronous stream chunks (`IAsyncEnumerable<string>`).
   - `AskSocraticGuidanceAsync(SocraticAskRequestPayload, CancellationToken)`: Direct synchronous request returning `SocraticAskResponseDto`.
2. **Infrastructure Client (`AiTutorClient`)**:
   - Consumes `POST /api/v1/socratic/ask-stream` with `HttpCompletionOption.ResponseHeadersRead`.
   - Parses incoming SSE lines (`data: {"type": "token", "token": "..."}`) with `JsonDocument` and yields tokens dynamically.
   - Graceful fallback: If connection fails, yields verified Socratic heuristic guidance.
3. **API Layer (`AiTutorController` & `Program.cs`)**:
   - `StrictTutorPolicy`: Fixed window rate limiter configured to 10 requests / minute per client (`429 Too Many Requests`).
   - `POST /api/practice/ai-tutor/ask-stream`: Emits `text/event-stream; charset=utf-8` with SSE events, terminating with `data: [DONE]\n\n`.
   - Identity extraction: Seamlessly resolves `StudentId` from Gateway `X-User-Id` header with payload fallback.

### 13.3 Human-in-the-Loop Reporting & Mentor Audit Integration (Phase 6)
- **Student Reporting Action**:
  - `POST /api/practice/ai-tutor/report`: Dispatches student feedback flags to Python FastAPI engine via `ReportInteractionAsync`.
  - Captures optional justification text and flags the record in `v_eval_ai.ai_tutor_interaction_logs` (`student_reported = TRUE`).
- **Mentor Audit Querying**:
  - `GET /api/practice/ai-tutor/interactions`: Fetches paginated interaction logs with `reportedOnly` filtering for mentor review.
- **Fail-Safe Operation**:
  - Downstream communication failures fallback to local logging ensuring the student experience is never disrupted.

---

## 14. CORE FLOW 5 — LEARNING ANALYTICS & CLASS HEATMAP ARCHITECTURE ACCEPTANCE

### 14.1 Architecture Overview & Hybrid Aggregation Strategy
- **Service Responsibility**: High-throughput multi-stakeholder progress monitoring and 2D matrix heatmap visualization across Student, Teacher, Parent, and Campus Director portals.
- **Latency Target**: Sub-300ms response time for dense classroom matrices (up to 30 students x 35 skills), surpassing the initial 3-second requirement.
- **Hybrid Aggregation Engine**:
  - **Fast-Path (Write-Through Micro-update)**: When a student completes an adaptive quiz or submits a proctored mock exam, a lightweight event updates their respective row/cell in `practice.ClassSkillHeatmaps` and invalidates the cached class matrix in Redis (`O(1)` runtime).
  - **Batch-Path (Background Sweep Worker)**: An `IHostedService` (`ClassHeatmapAggregationWorker`) triggers every 15 minutes to compute statistical distributions (Mean `` `\overline{P(L_t)}` ``, sample standard deviation `` `\sigma` ``, struggling rate, and bimodal polarization flags) and persists aggregate snapshots into `practice.ClassHeatmapSummaries`.

### 14.2 Pedagogical Rules & Psychometric Formulations
1. **Three-Tier Warning Threshold**:
   - `CRITICAL_RED`: Triggered if `` `\ge 40\%` `` of students in the class have `` `P(L_t) < 0.50` `` OR class mean `` `\overline{P(L_t)} < 0.50` ``.
   - `WARNING_AMBER`: Triggered if `` `20\% \le` `` struggling rate `` `< 40\%` `` OR `` `0.50 \le \overline{P(L_t)} < 0.70` ``.
   - `SAFE_GREEN`: Achieved when `` `\ge 70\%` `` of students master the skill with `` `P(L_t) \ge 0.70` ``.
2. **Bimodal Polarized Distribution Warning**:
   - When `` `\sigma_s \ge 0.28` `` and struggling rate `` `\ge 30\%` ``, flags `is_bimodal = true` to alert the teacher against uniform lecturing, recommending micro-group partitioning instead.
3. **Parent Exam Readiness Index (`` `R_{\text{exam}}` ``)**:
   - Formulated as: `` `R_{\text{exam}} = 0.50 \cdot S_{\theta} + 0.35 \cdot C_{\text{BKT}} + 0.15 \cdot F_{\text{consistency}}` ``.
   - Blends standardized IRT latent ability, comprehensive BKT skill coverage, and weekly study consistency.
4. **Active Study Day & Anti-Vanity Streak Verification**:
   - Requires tangible study proof (1 completed adaptive practice attempt OR `` `\ge 15` `` minutes video watching OR 1 completed mock exam) to increment daily streak counters.

### 14.3 Phase 1 Database & EF Core Entities Acceptance
1. **Domain Entities Implemented**:
   - [`ClassSkillHeatmap`](../V-Eval-Practice_Service.Domain/Entities/ClassSkillHeatmap.cs): Primary key `Id`, foreign key `ClassId` (cascade delete), `StudentId`, `SkillId`, `DomainCode`, `PltValue`, `MasteryLevel`, `LastAssessmentType`, `UpdatedAt`.
   - [`ClassHeatmapSummary`](../V-Eval-Practice_Service.Domain/Entities/ClassHeatmapSummary.cs): Primary key `Id`, foreign key `ClassId` (cascade delete), `SkillId`, `AveragePlt`, `StrugglingCount`, `TotalStudents`, `StrugglingRate`, `StdDevPlt`, `AlertStatus`, `IsBimodal`, `CalculatedAt`.
   - [`StudentDailyActivity`](../V-Eval-Practice_Service.Domain/Entities/StudentDailyActivity.cs): Primary key `Id`, `StudentId`, `ActivityDate` (`date`), `StudyTimeMinutes`, `PracticeQuestionsSolved`, `VideoMinutesWatched`, `MockExamsTaken`, `IsStreakCounted`, `IsFrozen`.
   - [`StudentReadinessMetric`](../V-Eval-Practice_Service.Domain/Entities/StudentReadinessMetric.cs): Primary key `Id`, unique `StudentId`, `NormalizedTheta`, `SkillCoveragePlt`, `ConsistencyScore`, `ExamReadinessIndex`, `ReadinessTier`, `StudyHoursThisWeek`, `CurrentStreakDays`.
2. **Infrastructure Persistence & Fluent API Mapping**:
   - Verified 4 `DbSet` registrations in [`PracticeDbContext`](../V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs).
   - Unique constraints enforced: `uq_class_student_skill`, `uq_class_skill_summary`, `uq_student_activity_date`, `idx_readiness_student_id`.
   - Explicit schema isolation to `v_eval_practice`.
3. **Automated DDL Provisioning**:
   - Database startup pipeline in [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs) provisions all 4 tables and their indexes dynamically with `CREATE TABLE IF NOT EXISTS`.
   - Standalone migration script maintained in [`SQL_Migration_Flow5_Analytics.sql`](../../docs/SQL/SQL_Migration_Flow5_Analytics.sql).

### 14.4 Phase 2 Hybrid Aggregation Engine & Background Worker Acceptance
1. **Repository Abstractions & Implementations**:
   - [`IClassHeatmapRepository`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassHeatmapRepository.cs) & [`ClassHeatmapRepository`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs): Multi-criteria heatmap queries, domain filtering, single-cell updates, and batch summary upserts.
   - [`IStudentActivityRepository`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IStudentActivityRepository.cs) & [`StudentActivityRepository`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/StudentActivityRepository.cs): Backward streak tracing algorithm, weekly study hours aggregation, and readiness metric persistence.
2. **Matrix Caching Strategy**:
   - [`IClassHeatmapCacheService`](../V-Eval-Practice_Service.Application/Common/Interfaces/Services/IClassHeatmapCacheService.cs) & [`ClassHeatmapCacheService`](../V-Eval-Practice_Service.Infrastructure/Caching/ClassHeatmapCacheService.cs): High-performance in-memory cache leveraging `IMemoryCache` with concurrent key tracking and class-level cache invalidation (`InvalidateClassHeatmapAsync`).
3. **Core Aggregator Service**:
   - [`IClassHeatmapAggregatorService`](../V-Eval-Practice_Service.Application/Common/Interfaces/Services/IClassHeatmapAggregatorService.cs) & [`ClassHeatmapAggregatorService`](../V-Eval-Practice_Service.Infrastructure/Services/ClassHeatmapAggregatorService.cs):
     - Complete implementation of the psychometric formula: mean ability, struggling rates, standard deviation `` `\sigma` ``, bimodal polarization culling, and 3-tier pedagogical alert generation (`CRITICAL_RED`, `WARNING_AMBER`, `SAFE_GREEN`).
     - Composite Parent Exam Readiness Index: `` `R_{\text{exam}} = 0.50 \cdot S_{\theta} + 0.35 \cdot C_{\text{BKT}} + 0.15 \cdot F_{\text{consistency}}` ``.
     - Active Study Day evaluation logic across adaptive quiz attempts, video lectures, and mock exams.
4. **Periodic 15-Minute Background Worker**:
   - [`ClassHeatmapAggregationWorker`](../V-Eval-Practice_Service.Infrastructure/BackgroundJobs/ClassHeatmapAggregationWorker.cs): Registered `IHostedService` periodically running in the background every 15 minutes across all active classes with graceful cancellation tokens.
5. **Real-time Write-Through Integration**:
   - Integrated into [`SubmitAnswerCommandHandler`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/SubmitAnswer/SubmitAnswerCommandHandler.cs) (step 10), [`SubmitMockExamCommandHandler`](../V-Eval-Practice_Service.Application/Features/MockExams/Commands/SubmitMockExam/SubmitMockExamCommandHandler.cs) (step 7), and [`TrackVideoCommandHandler`](../V-Eval-Practice_Service.Application/Features/Stages/Commands/TrackVideo/TrackVideoCommandHandler.cs) to deliver instant zero-lag updates to student streak and class heatmap.

### 14.5 Phase 3 Flow 1: Student Dashboard API & CQRS Handler Acceptance
1. **REST Controller**:
   - [`AnalyticsController`](../V-Eval-Practice_Service.API/Controllers/AnalyticsController.cs) exposed under route `api/practice/analytics`.
   - Endpoint: `GET /api/practice/analytics/student/{studentId:guid}/dashboard`.
2. **CQRS Architecture**:
   - Query: [`GetStudentDashboardQuery`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQuery.cs).
   - Handler: [`GetStudentDashboardQueryHandler`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetStudentDashboard/GetStudentDashboardQueryHandler.cs).
   - Zero direct DbContext dependency in Application layer; fully abstracted via `IExamSubmissionRepository`, `ILearningRoadmapRepository`, `IStudentActivityRepository`, `IClassHeatmapRepository`, and `IIdentityGrpcClient`.
3. **Core Features Verified**:
   - 4-Domain Radar Competency aggregation from real-time heatmaps.
   - DAG Roadmap milestone completion percentage and current milestone tracking.
   - Comprehensive streak analytics (current streak, longest streak, freeze status, 7-day visual history).
   - Resilient onboarding detection (`needsOnboarding = true`) for new students with insufficient historical data.

### 14.6 Phase 3 Flow 2: Class Heatmap & Force Aggregate Endpoints Acceptance
1. **REST Controller**:
   - Extended [`ClassesController`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs) under route `api/practice/classes`.
   - Endpoints:
     - `GET /api/practice/classes/{classId:guid}/heatmap` (Class Heatmap Matrix).
     - `POST /api/practice/classes/{classId:guid}/heatmap/force-aggregate` (Manual Re-computation Sweep).
2. **CQRS Architecture**:
   - Query: [`GetClassHeatmapQuery`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQuery.cs) & Handler [`GetClassHeatmapQueryHandler`](../V-Eval-Practice_Service.Application/Features/Classes/Queries/GetClassHeatmap/GetClassHeatmapQueryHandler.cs).
   - Command: [`ForceAggregateHeatmapCommand`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/ForceAggregateHeatmap/ForceAggregateHeatmapCommand.cs) & Handler [`ForceAggregateHeatmapCommandHandler`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/ForceAggregateHeatmap/ForceAggregateHeatmapCommandHandler.cs).
3. **Core Features Verified**:
   - Sub-300ms response guarantee via Cache-First architecture backed by `IClassHeatmapCacheService`.
   - Dynamic domain filtering (`domainCode`) and mastery thresholding (`minMastery`).
   - Automated pedagogical alert triggers: flag skills with `` `\text{StrugglingRate} \ge 40\%` `` or `` `\overline{P(L_t)} < 0.50` `` as `CRITICAL_RED`.
   - Bimodal polarization detection (`isBimodal = true`) delivering micro-group pedagogical recommendations.
   - 3-tier student risk segmentation: `HIGH_RISK` (`` `\ge 2` `` weak skills), `MEDIUM_RISK` (1 weak skill), and `SAFE`.
   - Manual override endpoint allowing teachers/administrators to force immediate re-computation and cache refresh.

### 14.7 Phase 3 Flow 3: 1-Click Pedagogical Action Live Session Acceptance
1. **REST Controller**:
   - Exposed endpoint in [`ClassesController`](../V-Eval-Practice_Service.API/Controllers/ClassesController.cs):
     - `POST /api/practice/classes/{classId:guid}/heatmap/trigger-live-session`.
2. **CQRS Architecture**:
   - Command: [`TriggerHeatmapLiveSessionCommand`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/TriggerHeatmapLiveSession/TriggerHeatmapLiveSessionCommand.cs).
   - Handler: [`TriggerHeatmapLiveSessionCommandHandler`](../V-Eval-Practice_Service.Application/Features/Classes/Commands/TriggerHeatmapLiveSession/TriggerHeatmapLiveSessionCommandHandler.cs).
   - Repository Extensions: Added `AddLiveSessionAsync` and `GetNodesBySkillAndStudentIdsAsync` in [`ILearningRoadmapRepository`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/ILearningRoadmapRepository.cs) and [`LearningRoadmapRepository`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/LearningRoadmapRepository.cs).
3. **Core Features Verified**:
   - Dynamic identification of struggling students (`` `P(L_t) < 0.50` ``) directly from class heatmaps.
   - Atomic creation of scheduled `LiveSession` instances linked to the assigned teacher.
   - Automated propagation to active DAG `RoadmapNodes`, binding targeted students to the newly scheduled session without requiring manual page navigation.

### 14.8 Phase 3 Flow 4: Parent Companion Portal Acceptance
1. **REST Controller**:
   - Exposed endpoint in [`AnalyticsController`](../V-Eval-Practice_Service.API/Controllers/AnalyticsController.cs):
     - `GET /api/practice/analytics/parent/{parentId:guid}/children`.
2. **CQRS Architecture**:
   - Query: [`GetParentDashboardQuery`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQuery.cs).
   - Handler: [`GetParentDashboardQueryHandler`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQueryHandler.cs).
   - Inter-Service Integration: Extended [`IIdentityGrpcClient`](../V-Eval-Practice_Service.Application/Common/Interfaces/IIdentityGrpcClient.cs) and [`IdentityGrpcClient`](../V-Eval-Practice_Service.Infrastructure/GrpcClients/IdentityGrpcClient.cs) with `GetParentStudentsAsync` calling Identity Service gRPC.
3. **Core Features Verified**:
   - Automatic retrieval or just-in-time computation of composite Exam Readiness Metric `` `R_{\text{exam}}` `` with multi-tier classification (`READY`, `NEAR_READY`, `AT_RISK`).
   - Self-study discipline monitoring comparing 7-day verified study hours against the 12-hour baseline.
   - Curated `AiParentAlerts` generating contextual success markers and parental nudges without exposing raw psychometric complexity.

### 14.9 Phase 3 Flow 5: Campus Comparative Heatmap Acceptance
1. **REST Controller**:
   - Exposed endpoint in [`AnalyticsController`](../V-Eval-Practice_Service.API/Controllers/AnalyticsController.cs):
     - `GET /api/practice/analytics/campus/{campusId:guid}/comparative-heatmap`.
2. **CQRS Architecture**:
   - Query: [`GetCampusComparativeHeatmapQuery`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetCampusComparativeHeatmap/GetCampusComparativeHeatmapQuery.cs).
   - Handler: [`GetCampusComparativeHeatmapQueryHandler`](../V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetCampusComparativeHeatmap/GetCampusComparativeHeatmapQueryHandler.cs).
   - Repository Extensions: Added `GetClassesByCampusIdAsync` in [`IClassHeatmapRepository`](../V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassHeatmapRepository.cs) and [`ClassHeatmapRepository`](../V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassHeatmapRepository.cs).
3. **Core Features Verified**:
   - Aggregated campus-wide mastery comparison across 4 foundational domains (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`).
   - Class-by-class vulnerability detection with 3-tier overall risk evaluation (`SAFE`, `MEDIUM_RISK`, `HIGH_RISK`) enabling academic managers to dispatch pedagogical interventions.

### 14.10 Phase 3 Backend Polish & Seed Data Acceptance
1. **Realistic Seed Data Provisioning**:
   - Class `11111111-2222-3333-4444-555555555555` ("Lớp ĐGNL Cơ sở 1 - ĐHQG TP.HCM") with 5 enrolled demo students (`3fa85f64-...` Hoàng, `4fa85f64-...` Trâm, `5fa85f64-...` Kiệt, `6fa85f64-...` My, `7fa85f64-...` Long).
   - 4 representative competence skills across core domains.
   - Purposeful 60% struggling rate (3/5 students with `` `P(L_t) < 0.50` ``) on "Toán logic mệnh đề & suy luận kéo theo" (`88888888-9999-aaaa-bbbb-cccccccccccc`) triggering immediate visual `CRITICAL_RED` alert on Teacher Heatmap.
   - 7 consecutive active study days (`StudentDailyActivities`) and exam readiness metric `` `R_{\text{exam}} = 82.4` `` (`READY`) with 12-day current streak.
2. **Inter-Service gRPC Contract Fulfillment**:
   - Identity Service gRPC server now implements `GetParentStudents` and `LinkParentStudent` directly backed by `ParentStudentRelations`, `Students`, and `Users` entities, eliminating client-side fallback necessity.
3. **Startup Auto-DDL & Seed Data Integrity (`Program.cs`)**:
   - Cleaned up embedded SQL string conflict artifacts in [`Program.cs`](../V-Eval-Practice_Service.API/Program.cs) and restored deterministic block scoping for `heatmapExists` and `predictionsExists`, guaranteeing clean idempotent startup provisioning for both Core Flow 5 and Core Flow 6 tables.


---

## 15. CORE FLOW 6 — SCORE PREDICTION & EARLY WARNING ACCEPTANCE (PHASE 1)

### 14.1 Architectural Overview
- **Domain Responsibilities**: Provides continuous standardized score forecasting with Standard Error of Measurement (SEM 95% confidence intervals), score deficit balancing, and Greedy Knapsack Remedial Prescription optimization.
- **Key Entities**:
  - `ScorePrediction`: Maps to table `v_eval_practice."ScorePredictions"`. Stores `PredictedScore`, `PredictedScoreMin`, `PredictedScoreMax`, `SemScore`, `TargetScore`, `DeficitScore`, and JSONB `PrescriptionItems`.
  - `SystemAlert`: Maps to table `v_eval_practice."SystemAlerts"` for 3-tier disciplinary and academic early warnings (BR-04).
- **Core Principles**:
  - Noise Cancellation: Confidence interval $[Min, Max]$ calculated via psychometric SEM prevents student panic from single-quiz deviations.
  - Micro-Prescription Layer: Selects top 2–3 question patterns optimizing Return On Investment ($ROI = \Delta Score / StudyHoursNeeded$) without restructuring the entire macro learning roadmap.

### 14.2 API 1 Implementation Specification
- **Endpoint**: `GET /api/practice/predictions/my-forecast`
- **Controller**: `PredictionsController.cs`
- **CQRS Handler**: `GetMyForecastQueryHandler.cs`
- **Data Flow**:
  1. Resolves `StudentId` from Gateway `X-User-Id` header with query parameter fallback.
  2. Queries `IScorePredictionRepository.GetLatestByStudentIdAsync`.
  3. Deserializes `PrescriptionItems` JSONB using `JsonNamingPolicy.SnakeCaseLower`.
  4. Classifies balance status (`ON_TRACK` for deficit $\le 0$, `AT_RISK` for $\le 30$, `CRITICAL` for $> 30$).
  5. Returns structured JSON containing forecast interval, deficit score, and prioritized remedial item list.
- **Acceptance Status**: 100% verified against PostgreSQL database and YARP API Gateway proxy.

### 14.3 API 2 Implementation Specification (Remedial Practice Session)
- **Endpoint**: `GET /api/practice/predictions/prescriptions/{patternId}/practice-session`
- **Controller**: `PredictionsController.cs`
- **CQRS Handler**: `GetPrescriptionSessionQueryHandler.cs`
- **Data Flow**:
  1. Validates `patternId` against student's active prescription items in `ScorePredictions`.
  2. If pattern not found or already remedied, returns RFC 7807 404 NotFound.
  3. Dispatches gRPC request to Content Service (`GetMilestoneQuizAsync`) requesting 3–5 isomorphic items for `SkillId`.
  4. Strips correct answer keys from question options to preserve test integrity.
  5. Implements resilient fallback generator (`GenerateFallbackQuestions`) ensuring the practice session remains accessible even during downstream service restarts.
- **Acceptance Status**: 100% verified live via unit endpoints and YARP API Gateway proxy.

### 14.4 API 3 Implementation Specification (Remedial Practice Submission & Deficit Recovery)
- **Endpoint**: `POST /api/practice/predictions/prescriptions/{patternId}/submit-session`
- **Controller**: `PredictionsController.cs`
- **CQRS Command & Handler**: `SubmitPrescriptionSessionCommand.cs` & `SubmitPrescriptionSessionCommandHandler.cs`
- **Data Flow**:
  1. Resolves `StudentId` from Gateway `X-User-Id` header (or query param).
  2. Validates `patternId` exists in student's latest active prescription record in `ScorePredictions`.
  3. Evaluates submitted answers against known key dictionary and isomorphic test schemas.
  4. Computes accuracy rate. If accuracy $\ge 67\%$:
     - Marks the prescription item as remedied (`is_remedied = true`).
     - Upgrades Bayesian Knowledge Tracing mastery posterior $P(L_t)$.
     - Decrements the student's `deficit_score` by `targetPrescription.DeltaScore`.
     - Serializes updated `PrescriptionItems` JSONB and persists to PostgreSQL.
  5. If accuracy $< 67\%$: Retains current deficit and returns constructive feedback advising review and retry.
- **Acceptance Status**: 100% verified live with successful deficit decrement (Happy Case) and strict threshold rejection (Unhappy Case).

### 14.5 API 4 Implementation Specification (Forecast & Prescription Recalculation Engine)
- **Endpoint**: `POST /api/practice/predictions/recalculate`
- **Controller**: `PredictionsController.cs`
- **CQRS Command & Handler**: `RecalculatePredictionCommand.cs` & `RecalculatePredictionCommandHandler.cs`
- **Data Flow**:
  1. Resolves `StudentId` from Gateway `X-User-Id` header or request body.
  2. Queries existing prediction history and extracts current target score (defaults to 850).
  3. Re-estimates ability level taking into account recent stage progressions, remedied prescription items, or mock exam submissions.
  4. Calculates 95% confidence interval $[Min, Max]$ via Standard Error of Measurement ($SEM = 24.5$).
  5. Computes new deficit against target score and classifies status (`ON_TRACK`, `AT_RISK`, `CRITICAL`).
  6. Re-executes the Knapsack ROI selection engine, prioritizing top 2–3 question patterns that yield highest score gain per study hour ($ROI = \Delta Score / H$).
  7. Inserts new `ScorePrediction` audit record into PostgreSQL `v_eval_practice."ScorePredictions"`.
- **Acceptance Status**: 100% verified live via unit endpoints and Gateway proxy.

### 14.6 API 5 Implementation Specification (Personal Early Warnings Query)
- **Endpoint**: `GET /api/practice/early-warnings/my-alerts`
- **Controller**: `EarlyWarningsController.cs`
- **CQRS Query & Handler**: `GetMyAlertsQuery.cs` & `GetMyAlertsQueryHandler.cs`
- **Data Flow**:
  1. Resolves `StudentId` from Gateway `X-User-Id` header with query parameter fallback.
  2. Queries `ISystemAlertRepository.GetByStudentIdAsync` to fetch all alerts for the student.
  3. Applies client-specified filtering: `unreadOnly` (boolean) and `alertType` (`YELLOW`, `RED`, `UNREALISTIC_GOAL`, `GREEN`).
  4. Computes invariant high-level summary counters: `TotalAlerts`, `UnreadCount`, `RedAlertsCount`, `YellowAlertsCount`.
  5. Maps domain entities to `SystemAlertDto` and returns a comprehensive `MyAlertsResponseDto`.
- **Acceptance Status**: 100% verified live with full support for unread/read flags, alert category segmentation, and Mentor intervention metadata.

### 14.7 API 6 Implementation Specification (Mark Alert As Read)
- **Endpoint**: `PATCH /api/practice/early-warnings/{alertId}/read`
- **Controller**: `EarlyWarningsController.cs`
- **CQRS Command & Handler**: `MarkAlertAsReadCommand.cs` & `MarkAlertAsReadCommandHandler.cs`
- **Data Flow**:
  1. Resolves `StudentId` from Gateway `X-User-Id` header with query parameter fallback.
  2. Queries alert record by `alertId` from `ISystemAlertRepository.GetByIdAsync`.
  3. Enforces multi-tenant ownership guard: returns RFC 7807 403 Forbidden if the requesting student attempts to update another student's notification.
  4. Flips `IsRead = true` and updates database record via `ISystemAlertRepository.UpdateAsync`.
  5. Returns idempotent confirmation payload containing updated `AlertId`, `IsRead: true`, and `ReadAt` timestamp.
- **Acceptance Status**: 100% verified live with validation handling, ownership security checks, and badge synchronization.

### 14.8 API 7 Implementation Specification (Mentor Early Warnings Dashboard)
- **Endpoint**: `GET /api/practice/early-warnings/dashboard`
- **Controller**: `EarlyWarningsController.cs`
- **CQRS Query & Handler**: `GetAlertsDashboardQuery.cs` & `GetAlertsDashboardQueryHandler.cs`
- **Data Flow**:
  1. Resolves `MentorId` from Gateway `X-User-Id` header and optional `classId` query parameter.
  2. Queries class context and associated student enrollments via `IClassEnrollmentRepository`.
  3. Queries alerts via `ISystemAlertRepository.GetAlertsByClassAsync` (or system-wide via `GetAllAlertsAsync`).
  4. Applies status filter: active pending cases (`isResolved = false`), resolved cases (`isResolved = true`), or all cases (`isResolved = null`), along with `alertType` categorization.
  5. Enriches each student alert with real-time ability projections: latest `PredictedScore`, `TargetScore`, and `DeficitScore` from `IScorePredictionRepository`.
  6. Computes aggregate KPI counters: `TotalAlerts`, `ActiveAlertsCount`, `RedAlertsCount`, `YellowAlertsCount`, `UnrealisticGoalCount`, `ResolvedAlertsCount`.
- **Acceptance Status**: 100% verified live via unit endpoints and Gateway proxy.

### 14.9 API 8 Implementation Specification (Mentor Pedagogical Intervention Resolution)
- **Endpoint**: `POST /api/practice/early-warnings/{alertId}/resolve`
- **Controller**: `EarlyWarningsController.cs`
- **CQRS Command & Handler**: `ResolveAlertCommand.cs` & `ResolveAlertCommandHandler.cs`
- **Data Flow**:
  1. Resolves `MentorId` from Gateway `X-User-Id` header or request body.
  2. Validates `ResolutionNotes` payload is provided and non-empty.
  3. Queries target alert record via `ISystemAlertRepository.GetByIdAsync`.
  4. Updates record: assigns `HandledBy = MentorId`, `ResolutionNotes`, stamps `ResolvedAt = DateTime.UtcNow`, and marks `IsRead = true`.
  5. Persists update to PostgreSQL via `ISystemAlertRepository.UpdateAsync`.
  6. Returns structured audit response confirming closure of the intervention ticket.
- **Acceptance Status**: 100% verified live with input validation and audit logging.

### 14.10 API 9 Implementation Specification (Tripartite Counseling Scheduling for Unrealistic Goals)
- **Endpoint**: `POST /api/practice/early-warnings/{alertId}/schedule-counseling`
- **Controller**: `EarlyWarningsController.cs`
- **CQRS Command & Handler**: `ScheduleCounselingCommand.cs` & `ScheduleCounselingCommandHandler.cs`
- **Data Flow**:
  1. Resolves `MentorId` from Gateway `X-User-Id` header or request body (`mentor_id`).
  2. Validates request parameters: ensures `counseling_date` is scheduled in the future, and `proposed_target_score` is within standard V-Eval examination range (0–1200 points).
  3. Queries target alert record by `alertId` from `ISystemAlertRepository.GetByIdAsync`.
  4. Formulates a tripartite meeting record (Parent - Student - Mentor) containing location, proposed feasible score, and pedagogical guidance notes.
  5. Marks the alert status as resolved (`IsResolved = true`, `HandledBy = MentorId`, `ResolvedAt = DateTime.UtcNow`, `IsRead = true`).
  6. Updates PostgreSQL database via `ISystemAlertRepository.UpdateAsync`.
  7. Returns confirmation payload containing meeting coordinates, proposed score, and confirmation status `SCHEDULED`.

---

## 15. UNIFIED MASTER DATABASE SCHEMA & HYBRID ERD ACCEPTANCE (SCHEMA V4.1)

### 15.1 Offline Cohort Transition & LiveSessions Complete Deprecation
- **Deprecation**: Completely purged `LiveSessions` and `LiveSessionAttendance` domain entities, DbSets, repositories, and CQRS commands/queries from `V-Eval-Practice_Service`.
- **Roadmap Simplification**: Streamlined `RoadmapNodes` into a lean 2-component milestone model (Theoretical Video Material + Adaptive Consolidation Quiz), removing the `live_session_id` dependency.
- **Micro-Group Pedagogical Intervention**: Replaced online live triggering with physical in-class micro-groups (3–5 students, `ClassGroups` and `ClassGroupMembers`) and targeted worksheet assignments (`AssignGroupWorksheetCommand`).

### 15.2 Database Consolidation & Schema Alignment (`docs/SQL/SQL.sql`)
- **Single Source of Truth**: Unified master script `docs/SQL/SQL.sql` strictly mirrors Supabase PostgreSQL production instance.
- **Schema Distribution (47 Unified Entities)**:
  - `v_eval_identity` (13 tables): Complete RBAC, Identity, and 1:1 Actor profile hierarchy.
  - `v_eval_content` (8 tables): Three-tier competency hierarchy, DAG prerequisites, and Bloom question bank.
  - `v_eval_practice` (19 tables): Offline class management, micro-groups, P-L-A-R roadmaps, BKT/SM-2, proctoring, SEM forecast, early alerts, and heatmap analytics.
  - `v_eval_ai` (7 tables): RAG knowledge base, vector chunks (768d), and Level 4 Archetype Knowledge Graph with Socratic audit logs.
- **Total Tables**: Exactly 47 production tables with standard PostgreSQL types, constraints, and high-performance B-Tree / HNSW indexes.

### 15.3 Visual ERD Diagram Synchronization (`docs/SQL/Capstone.drawio`)
- **Hybrid Best-Practice (Option C)**:
  - **Solid Lines (Physical FK)**: 42 intra-service physical foreign keys enforced via PostgreSQL `REFERENCES` constraints.
  - **Dashed Lines (Logical Reference)**: 32 cross-service references verified at the application layer via high-performance HTTP/2 gRPC contracts.
- **Stepped Orthogonal (Manhattan Routing)**: Strict $90^\circ$ right-angle ziczac paths through dedicated corridors, anchor points at table boundaries, and arc jump bridges (`jumpStyle=arc; jumpSize=6`) avoiding overlaps.
- **Multi-Diagram Suite**:
  - `Trang-1`: Bounded Context Clustered ERD with full attribute columns.
  - `Trang-2`: Conceptual Entity ERD with clean Manhattan orthogonal routing.
  - `Trang-3`: Flat Full-Detail ERD displaying all 47 full-attribute tables across a 4-zone unclustered layout with wide corridors.


---

## 16. PAYOS PAYMENT INTEGRATION, COURSE REGISTRATION & ATOMIC PLAR ACTIVATION (SCHEMA V5.0)

### 16.1 Architecture Overview
- **Service Responsibility**: Coordinates tuition payments via VietQR/PayOS, lifecycle states of `CourseRegistration`, automated physical class assignment (`ClassEnrollment`), and initial milestone activation for the 4-step PLAR adaptive learning cycle.
- **Bounded Context Schema**: `v_eval_enrollment` (Entities: `Courses`, `CourseRegistrations`, `Payments`, `PaymentTransactions`).
- **Clean Architecture Transaction Abstraction**:
  - `IExecutionTransaction`: Application-layer interface abstracting `BeginTransactionAsync`, `CommitAsync`, and `RollbackAsync` without tying use cases directly to EF Core `IDbContextTransaction`.
  - `EfExecutionTransaction`: Infrastructure implementation wrapping PostgreSQL database transactions (`IsolationLevel.ReadCommitted`).

### 16.2 Core Use Cases (CQRS)
1. **CreatePaymentLinkCommand**:
   - Validates that the requested `Course` exists and is marked active.
   - Enforces business rule: rejects requests if student already possesses an active registration for the course.
   - Generates JavaScript-safe integer `orderCode` (`Random.Shared.NextInt64(1000000000, 9007199254740991)`).
   - Sanitizes and truncates description to maximum 25 characters without accents (e.g. `VEVAL CRS 1234567890`).
   - Dispatches payment request to `PayOSClient.PaymentRequests.CreateAsync` and returns the generated VietQR checkout URL.
2. **ProcessPayOsWebhookCommand (All-or-Nothing ACID Transaction)**:
   - **Step 1: HMAC-SHA512 Signature Verification**: Validates the cryptographic payload signature using `PayOSClient.Webhooks.VerifyAsync`.
   - **Step 2: Transaction Boundary**: Opens an explicit PostgreSQL transaction.
   - **Step 3: Idempotency Check**: If `Payment.Status == "SUCCESS"`, commits immediately and returns HTTP 200 without duplicate execution.
   - **Step 4: Payment State Update**: Sets `Status = "SUCCESS"`, records counter account details (`CounterAccountBankName`, `CounterAccountName`, `CounterAccountNumber`), and records `PaidAt = DateTime.UtcNow`.
   - **Step 5: Registration Activation**: Changes `CourseRegistration.Status` to `ACTIVE`, computing `StartDate` and `EndDate` based on course duration weeks.
   - **Step 6: Automated Class Allocation**: Allocates student into an active `Class` with available capacity (`ClassEnrollment`).
   - **Step 7: PLAR Roadmap Initialization**: Generates a 4-milestone `LearningRoadmap`, immediately unlocking Milestone 1 (`Status = "IN_PROGRESS"`) while keeping downstream nodes `LOCKED`.
   - **Step 8: Financial Audit Trail**: Appends an audit log into `PaymentTransactions` storing raw payload, IP address, and timestamp.
   - **Step 9: Atomic Commit**: Commits all state changes atomically. Any unexpected exception triggers a full rollback.
3. **GetPaymentStatusQuery**:
   - Queries current status from database with fallback active polling to PayOS API if status is pending.
4. **GetPaymentTransactionsQuery**:
   - Retrieves chronological audit trail for finance compliance.

### 16.3 Verification & Quality Assurance
- **Unit Test Suite**: 8 specialized unit tests in `Commands/Payments/` covering happy path link creation, conflict handling, signature spoofing rejection, webhook idempotency, and transactional rollback on database faults.
- **Test Metrics**: 12/12 test cases passing (100% success rate), zero build warnings or compiler errors.

---

## 17. CORE FLOW 1 TO CORE FLOW 5 REAL-TIME WRITE-THROUGH SYNCHRONIZATION
- **Unified Diagnostic Persistence (`SubmitDiagnosticCommandHandler.cs`)**:
  - Supports both Content Service canonical exams and AI-generated 30-question diagnostic assessments via optional per-question grading metadata (`CorrectOption`, `SkillId`, `DomainId`, `DifficultyLevel`) and deterministic MD5 skill UUID mapping.
  - Immediately synchronizes completed diagnostic priors into `LearningProfiles`, `ClassSkillHeatmaps` (across `DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`), and `StudentDailyActivities` (`MockExamsTaken`, `StudyTimeMinutes`, `IsStreakCounted = true`).
- **Authentic Student Analytics Aggregation (`GetStudentDashboardQueryHandler.cs`)**:
  - Evaluates `NeedsOnboarding` strictly against real `ExamSubmissions`, `ClassSkillHeatmaps`, and `StudentDailyActivities`.
  - Computes proportional V-ACT 1200-scale score estimates (`TotalCorrect / TotalQuestions * 1200` for 30-question diagnostics with `±45` SEM margin), authentic 4-domain radar competencies, merged consecutive active streaks, and chronological history across both diagnostic and mock exams.

### [03/11/2026] - Architecture Acceptance: Socratic Multi-Turn Contract Alignment & Universal Fallback
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Common/Interfaces/IAiTutorClient.cs`
  - `V-Eval-Practice_Service.API/Controllers/AiTutorController.cs`
  - `V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs`
- **Key Architectural Deliverables**:
  1. **API Contract Extension for Multi-Turn Dialogue (`StudentQuery`)**:
     - Extended `AskTutorRequest` and `SocraticAskRequestPayload` with `student_query` serialization to forward interactive student prompts to FastAPI RAG `:8000`.
  2. **Universal Pedagogical Fallback**:
     - Re-engineered `GenerateStreamFallback` in `AiTutorClient.cs` to eliminate domain-biased calculus phrases ("dấu của đạo hàm $y'$"), adopting a generalized Socratic contradiction-testing template applicable to STEM, Logic, Linguistics, and Social Sciences.
  3. **Verification**:
     - Clean compilation with 0 warnings, 0 errors, and 12/12 passing unit tests.

### [04/11/2026] - Architecture Acceptance: Decoupling Freeform Socratic Dialogue & Nullable Option Interception
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.API/Controllers/AiTutorController.cs`
  - `V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs`
- **Key Architectural Deliverables**:
  1. **Nullable Option Payload Normalization**:
     - Upgraded `AskTutorRequest` schema so `StudentWrongOption` and `CorrectOption` default to nullable. In endpoints `POST /api/practice/ai-tutor/ask` and `ask-stream`, whitespace or null options are converted into `"NONE"`, preventing false accusations while adhering to FastAPI Pydantic constraints.
  2. **Streaming Fallback Greeting Interceptor**:
     - Embedded greeting detection in `GenerateStreamFallback` that returns a friendly, pedagogical Socratic greeting directly without vector database matching or misaligned math trap discussions.
  3. **Verification**:
     - `dotnet test` passed 12/12 (100%).

### [05/11/2026] - Architecture Acceptance: Resilient Payload Normalization, Greeting Interception & Adaptive DAG Generation
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.API/Controllers/AiTutorController.cs`
  - `V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs`
- **Key Architectural Deliverables**:
  1. **Model Binding Resilience & Automatic Fallback**:
     - Marked all fields in `AskTutorRequest` (`QuestionId`, `QuestionLatex`, `StudentWrongOption`, `CorrectOption`) as optional nullable types.
     - Implemented seamless server-side resolution: if `QuestionLatex` is omitted, it automatically falls back to `StudentQuery`; if `QuestionId` is missing, a fresh UUID is dynamically synthesized.
     - Completely eliminated ASP.NET Core automatic 400 Bad Request rejection on freeform dialogues or immediate quick-action prompts.
  2. **Enhanced Vietnamese Greeting Detection**:
     - Extended `GenerateStreamFallback` in `AiTutorClient.cs` to match common Vietnamese honorific greetings (`"hi gia sư"`, `"chào gia sư"`, `"thầy ơi"`), guaranteeing that network failover returns an encouraging teacher greeting instead of formulaic question analysis.
  3. **Adaptive Learning DAG Initialization**:
     - Successfully triggered `POST /api/practice/roadmaps/generate` with the student's completed diagnostic assessment, persisting an active 470-milestone DAG path in PostgreSQL `v_eval_practice.learning_roadmaps` and resolving 404 queries on `/my-roadmap`.
  4. **Verification**:
     - .NET 9 clean build (0 warning, 0 error).
     - 12/12 xUnit tests passed in `V-Eval-Practice_Service.Tests`.
     - Validated live via Gateway HTTP POST `/api/practice/ai-tutor/ask-stream`.

### [06/11/2026] - Architecture Acceptance: Zero-Mock Data Invariant & Pure Database Integrity for Parent Companion Portal
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQueryHandler.cs`
- **Key Architectural Deliverables**:
  1. **Strict Elimination of Synthetic Student Injection**:
     - Removed the synthetic test fallback that injected a demo student (`Phạm Minh Hoàng`, `3fa85f64-5717-4562-b3fc-2c963f66afa6`) when gRPC returned an empty student list.
     - For new parent registrations or parents with unlinked accounts, `GetParentDashboardQueryHandler` returns an empty array `children: []`, directly driving the authentic unlinked state on the frontend with the 3 real linking methods (Account code/PIN, Link/QR, 2-way in-app confirmation).
  2. **Authentic Metric Invariants**:
     - Defaulted non-existent student metrics to `0.0` and status to `"PREPARING"`, replacing hardcoded numbers (`82.4`, `14.5` study hours, `12` day streak).
     - Generated dynamic AI pedagogical parent alerts based on actual student readiness and study hours.
  3. **Verification**:
     - Solution compilation: 0 Error(s).

### [06/11/2026] - Architecture Acceptance: Asynchronous Channel Streaming Resilience & Auto Fallback Defense
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Infrastructure/HttpClients/AiTutorClient.cs`
- **Key Architectural Deliverables**:
  1. **Producer-Consumer Streaming via `System.Threading.Channels`**:
     - Refactored `StreamSocraticGuidanceAsync` using `Channel.CreateUnbounded<string>()` to decouple network HTTP stream consumption from the iterator's `yield return`.
     - Wrapped network reading in robust exception handling, intercepting connection aborts, gateway resets, and idle timeouts without crashing the outer ASP.NET Core pipeline.
  2. **Zero-Token Auto Fallback Delivery**:
     - Enforced a zero-empty-response invariant: if network interruption occurs before any tokens are transmitted (`!hasEmittedToken`), the client automatically emits `GenerateStreamFallback(payload)`.
     - Completely eliminated downstream blank messages, preventing the Web Client from remaining stalled at three dots `...`.
  3. **Verification**:
     - .NET 9 clean build (0 warning, 0 error).
     - 12/12 xUnit unit tests passed in `V-Eval-Practice_Service.Tests`.

### [06/11/2026] - Architecture Acceptance: Automated Background Early Warning Sweep Worker & Resilient Multi-Channel Notification Dispatcher (Email & FCM Push)
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **SDD Compliance**: Figures 56 & 57 (Core Flow 6: Early Warning Sweep & Multi-Channel Intervention Dispatch, SDD Checklist Item 07).
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Common/Interfaces/Services/INotificationDispatcher.cs`
  - `V-Eval-Practice_Service.Application/Common/Interfaces/Services/IEarlyWarningSweepService.cs`
  - `V-Eval-Practice_Service.Infrastructure/Services/NotificationDispatcher.cs`
  - `V-Eval-Practice_Service.Infrastructure/Services/EarlyWarningSweepService.cs`
  - `V-Eval-Practice_Service.Infrastructure/BackgroundJobs/EarlyWarningSweepWorker.cs`
  - `V-Eval-Practice_Service.Infrastructure/DependencyInjection.cs`
  - `V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs`
- **Key Architectural Deliverables**:
  1. **Automated Background Early Warning Sweep Worker (`EarlyWarningSweepWorker`)**:
     - Inherits from `BackgroundService` (`IHostedService`) to execute automated background sweeps without blocking service bootstrap (incorporates a 25-second warm-up delay and runs periodically every 30 minutes or configured schedule).
     - Evaluates 3-tier business rule **BR-04** against real student telemetry:
       - `UNREALISTIC_GOAL`: Goal deficit `` `\Delta \ge 200` `` or Target `` `\ge 1000` `` with Predicted `` `< 750` ``. Recommends 3-way counseling (Parent - Student - Mentor).
       - `RED` (High Risk): Weekly self-study time `< 2.0h` or readiness score `` `R_{\text{exam}} < 40.0` ``. Urgent intervention required.
       - `YELLOW` (Warning): Weekly self-study `< 6.0h` or readiness score `` `R_{\text{exam}} < 60.0` ``. Study discipline reminder.
     - Implements 24-hour deduplication guard per student & alert type, commits `SystemAlert` records into PostgreSQL `v_eval_practice."SystemAlerts"`, and automatically triggers multi-channel external dispatch.
  2. **Resilient Multi-Channel Notification Dispatcher (`NotificationDispatcher`)**:
     - **Email Channel (MailKit / MimeKit 4.17.0)**: Crafts responsive V-Eval branded HTML emails with color-coded risk indicators (Red `#dc2626`, Amber `#d97706`, Violet `#7c3aed`), score deficit telemetry breakdown, pedagogical counseling guidance, and 1-click CTA deep links to Parent/Student Portals. Dispatches simultaneously to student email and all linked parent emails retrieved via Identity Service gRPC.
     - **Mobile Push Channel (Firebase Cloud Messaging - FCM)**: Prepares high-priority push payloads targeted at `/topics/student_{id}` with deep link metadata (`click_action: "/parent/dashboard"`).
     - **Resilient Fallback Audit Logging**: Gracefully intercepts missing/unconfigured SMTP relay credentials or FCM keys by emitting structured audit events (`[NOTIFICATION DISPATCHER - EMAIL AUDIT]` & `[NOTIFICATION DISPATCHER - FCM AUDIT]`), ensuring zero daemon crash risk in air-gapped or staging environments.
  3. **On-Demand REST Trigger Endpoint**:
     - Exposed `POST /api/practice/early-warnings/sweep?classId={guid}` on `EarlyWarningsController` for immediate manual or integration testing triggers.
  4. **Verification**:
     - .NET 9 clean build: 0 Warnings, 0 Errors.
     - 12/12 xUnit unit tests in `V-Eval-Practice_Service.Tests` passed (100%).
     - Live daemon runtime verification: Successfully executed automated background sweep, evaluated rule BR-04, persisted alerts, and generated resilient multi-channel notification audit events.

### [08/11/2026] - Architecture Acceptance: Core Flow 6 Backend & Gateway Alignment (Schema Sync, Dual JWT/Header Auth & Forecast Auto-Initialization)
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs`
  - `V-Eval-Practice_Service.API/Program.cs`
  - `V-Eval-Practice_Service.API/Controllers/Base/ApiControllerBase.cs`
  - `V-Eval-Practice_Service.API/Controllers/PredictionsController.cs`
  - `V-Eval-Practice_Service.API/Controllers/EarlyWarningsController.cs`
  - `V-Eval-Practice_Service.API/Controllers/MistakesController.cs`
  - `V-Eval-Practice_Service.Application/Features/Predictions/Queries/GetMyForecast/GetMyForecastQueryHandler.cs`
  - `V-Eval-Practice_Service.Application/Features/Predictions/Commands/RecalculatePrediction/RecalculatePredictionCommandHandler.cs`
- **Key Architectural Deliverables**:
  1. **PostgreSQL `MistakeNotebooks.status` & `Classes.course_id` Schema & Fluent API Synchronization**:
     - Mapped `MistakeNotebook.Status` to snake-case column `status` (`VARCHAR(50) NOT NULL DEFAULT 'NEW_MISTAKE'`) and `Class.CourseId` to `course_id` in `PracticeDbContext.cs`, alongside idempotent `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` DDL in `Program.cs`, completely resolving PostgreSQL `42703` runtime and startup exceptions across `POST /api/practice/predictions/recalculate`, `MistakesController`, `Classes`, and class-filtered `EarlyWarningsController` endpoints.
     - Synchronized lifecycle transitions (`MistakeLifecycleState`) across `TagCognitiveErrorCommandHandler` and `SubmitDailyReviewCommandHandler`.
  2. **Dual-Mode Identity Resolution (Gateway Trusted `X-User-Id` + Direct JWT Bearer)**:
     - Registered `Microsoft.AspNetCore.Authentication.JwtBearer` aligned with `Identity Service` and `API Gateway` `JwtSettings`, while exposing both `Bearer` and `X-User-Id` security schemes in Swagger UI (`AddSwaggerGen`).
     - Added `ResolveUserId(Guid? explicitUserId)` in `ApiControllerBase` (resolving `X-User-Id` header -> authenticated JWT `sub` / `NameIdentifier` claim -> explicit query/body fallback) and applied it uniformly across `PredictionsController`, `EarlyWarningsController`, and `MistakesController`.
  3. **Zero-404 Automatic Score Prediction Initialization**:
     - Enhanced `GetMyForecastQueryHandler` to automatically dispatch `RecalculatePredictionCommand` (`TriggerSource = "AUTO_INIT"`) when a valid student queries `GET /api/practice/predictions/my-forecast` before any forecast row exists.
     - Upgraded `RecalculatePredictionCommandHandler` to derive the initial 1200-scale base score from the student's latest completed `ExamSubmission` and synthesize Knapsack ROI prescriptions.
  4. **Verification**:
     - Clean .NET 9 compilation (`0 Warning(s), 0 Error(s)`).
     - `14/14` xUnit unit tests passed in `V-Eval-Practice_Service.Tests` (including `CoreFlow6PredictionTests.cs`).
     - Verified live end-to-end against Supabase PostgreSQL both directly on `:5261` and through YARP API Gateway `:5212` (`200 OK` across all Core Flow 6 endpoints while preserving Gateway `401` anti-spoofing enforcement).

---

### [11/11/2026] - Architecture Acceptance: PayOS IPN Webhook Alias Route Synchronization
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.API/Controllers/PaymentsController.cs`
- **Key Architectural Deliverables**:
  1. **Dual Route Webhook IPN Reception**:
     - Decorated `ProcessPayOsWebhook` with absolute attribute `[HttpPost("/api/payments/payos-webhook")]` alongside class-level scoped route `[HttpPost("payos-webhook")]`.
     - Guarantees seamless interoperability with standard external PayOS payment notification callbacks and API Gateway path transforms.
  2. **Verification**:
     - Clean .NET 9 compilation (`0 Error(s)`).
     - Live mock signature audit verified through API Gateway returning HTTP 200/400 expected payload.

---

### [15/11/2026] - Architecture Acceptance: Server-to-Server gRPC Hydration Pipeline for Historical Test Reviews
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Common/Interfaces/IContentGrpcClient.cs`
  - `V-Eval-Practice_Service.Infrastructure/GrpcClients/ContentGrpcClient.cs`
  - `V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/DTOs/DiagnosticSubmissionDtos.cs`
  - `V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Queries/GetDiagnosticSubmissionById/GetDiagnosticSubmissionById.cs`
  - `V-Eval-Practice_Service.Application/Features/DiagnosticSubmissions/Commands/SubmitDiagnostic/SubmitDiagnosticCommandHandler.cs`
- **Key Architectural Deliverables**:
  1. **Cross-Service Binary gRPC Question Enrichment Pipeline**:
     - Extended `ExamQuestionKeyDto` and `QuestionResultDto` to accept LaTeX `Content`, `Options` list, `Explanation`, `PassageContent`, and `PassageTitle`.
     - In `ContentGrpcClient.GetExamAnswerKeysAsync`, mapped binary proto fields streamed from Content Service into application models.
  2. **Resilient Dual-Strategy Question Alignment**:
     - Automatically falls back to standard Diagnostic Exam ID (`11111111-1111-1111-1111-111111111111`) when legacy submission exams have been pruned from question matrices.
     - Implemented array-order pairing fallback (`orderedKeys[idx]`) ensuring that questions always map to valid ordinal numbers (1-30) and Bloom levels, eliminating the `"Câu 0: Bloom 0/6"` UI glitch.
  3. **Verification**:
     - Clean .NET 9 compilation (`0 Warning(s), 0 Error(s)`).
     - Live endpoint test `GET /api/practice/diagnostic-submissions/{id}` returned HTTP 200 with all 30 enriched questions containing real LaTeX expressions, 4 options, and passage context.


---

### [16/11/2026] - Architecture Acceptance: Multi-Turn Conversation History Propagation for Socratic AI Tutor
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Common/Interfaces/IAiTutorClient.cs`
  - `V-Eval-Practice_Service.API/Controllers/AiTutorController.cs`
- **Key Architectural Deliverables**:
  1. **DTO Contract Expansion (`ConversationTurnDto`)**:
     - Introduced `ConversationTurnDto(string Role, string? Text, string? Option = null)` and added `List<ConversationTurnDto>? ConversationHistory` to `SocraticAskRequestPayload`.
     - Serializes cleanly to `conversation_history` array under snake_case conventions consumed by the FastAPI AI Engine.
  2. **Controller Pipeline Propagation**:
     - Updated `AskTutorRequest` in `AiTutorController.cs` to accept `ConversationHistory`.
     - Forwarded `ConversationHistory` in both streaming (`GetSocraticStreamAsync`) and synchronous (`AskSocraticJsonAsync`) endpoints, ensuring conversational multi-turn context flows unbroken from Web Client down to Gemini AI.
  3. **Verification**:
     - Clean .NET 9 build with `0 Warning(s), 0 Error(s)`.
     - End-to-end integration verified: prompt payload correctly receives prior student and tutor turns.
---

### [15/11/2026] - Architecture Acceptance: Enterprise Academic Terms, Weekly Class Schedules, Automated Session Generation, Substitute/Makeup Sessions & Attendance Tracking
- **Architecture Acceptor**: ThinhTran2412 (Lead Reviewer / Architect).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Domain/Entities/AcademicTerm.cs`
  - `V-Eval-Practice_Service.Domain/Entities/ClassSchedule.cs`
  - `V-Eval-Practice_Service.Domain/Entities/ClassSession.cs`
  - `V-Eval-Practice_Service.Domain/Entities/SessionAttendance.cs`
  - `V-Eval-Practice_Service.Domain/Entities/Class.cs`
  - `V-Eval-Practice_Service.Domain/Entities/CourseRegistration.cs`
  - `V-Eval-Practice_Service.Infrastructure/Persistence/PracticeDbContext.cs`
  - `V-Eval-Practice_Service.Application/Features/Schedules/DTOs/ScheduleDtos.cs`
  - `V-Eval-Practice_Service.Application/Common/Interfaces/Services/IScheduleService.cs`
  - `V-Eval-Practice_Service.Infrastructure/Services/ScheduleService.cs`
  - `V-Eval-Practice_Service.API/Controllers/AcademicTermsController.cs`
  - `V-Eval-Practice_Service.API/Controllers/CoursesController.cs`
  - `V-Eval-Practice_Service.API/Controllers/ClassesController.cs`
  - `V-Eval-Practice_Service.API/Controllers/SchedulesController.cs`
  - `V-Eval-Practice_Service.API/Program.cs`
- **Key Architectural Deliverables**:
  1. **3-Tier Conceptual-to-Physical ERD Realization (`AcademicTerms`, `ClassSchedules`, `ClassSessions`, `SessionAttendances`)**:
     - Introduces `v_eval_enrollment."AcademicTerms"` (`AcademicTerm`) as a first-class entity linked via foreign key `term_id` to both `v_eval_practice."Classes"` and `v_eval_enrollment."CourseRegistrations"`, cleanly decoupling the **Course/Program dimension** (`Course`) from the **Temporal Intake/Semester dimension** (`AcademicTerm`).
     - Realizes `v_eval_practice."ClassSchedules"` (`ClassSchedule`) for recurring weekly patterns (`day_of_week`, `slot_number`, `start_time`, `end_time`, `room`) and `v_eval_practice."ClassSessions"` (`ClassSession`) for concrete dated sessions with support for substitute instructors (`teacher_id`), curriculum skill binding (`skill_id`, `topic_title`), and makeup session chains (`rescheduled_from_id`).
     - Realizes `v_eval_practice."SessionAttendances"` (`SessionAttendance`) to resolve the conceptual many-to-many attendance relationship (`User }o--o{ Session`) with full auditability (`status`, `check_in_at`, `recorded_by`, `note`).
  2. **Enterprise Single-Responsibility Separation of Controllers by Aggregate Root**:
     - `AcademicTermsController` (`/api/v1/academic-terms`, `/api/practice/academic-terms`): Dedicated to `AcademicTerm` lifecycle (`GET`, `POST`, `PATCH /{termId}/status`).
     - `CoursesController` (`/api/v1/courses`, `/api/practice/courses`): Dedicated to `Course` catalog management (`GET`, `POST`).
     - `ClassesController` (`/api/v1/classes`, `/api/practice/classes`): Unified Aggregate Root controller for `Class` (`GET`, `POST` class creation with optional weekly patterns, teacher assignment, K-Means auto-clustering, micro-groups, and heatmaps).
     - `SchedulesController` (`/api/v1/schedules`, `/api/practice/schedules`): Dedicated strictly to `ClassSchedules`, `ClassSessions`, `SessionAttendances`, Student Timetables, and Teacher Schedules.
  2. **Automated Session Generation & Conflict Detection Engine (`ScheduleService`)**:
     - Automatically expands weekly `ClassSchedules` across `[StartDate, EndDate]` into dated `ClassSessions`, enriches lesson titles from the Content Service gRPC skill tree, and detects both **Room Conflicts** and **Teacher Schedule Conflicts** across the campus.
     - Supports atomic rescheduling (`POST /api/v1/schedules/sessions/{sessionId}/reschedule`), marking the original session `RESCHEDULED` and spawning a linked makeup session (`RescheduledFromId`).
  3. **Attendance Write-Through to Daily Streak & Early Warning System (BR-04)**:
     - Submitting session attendance (`POST /api/v1/schedules/sessions/{sessionId}/attendances`) automatically credits session duration into `StudentDailyActivities` (`IsStreakCounted = true`) for `PRESENT`/`LATE` students, and evaluates cumulative unexcused `ABSENT` counts to trigger `YELLOW` (2 absences) or `RED` (3+ absences) `SystemAlerts`.
  4. **Multi-Dimensional Student Timetable & Teacher Schedule Queries**:
     - Exposes `GET /api/v1/schedules/students/{studentId}/timetable` and `GET /api/v1/schedules/teachers/{teacherId}/schedule` supporting filtering by `termId`, `courseId`, and `[fromDate, toDate]`, returning micro-group assignments for students and distinguishing `PRIMARY`, `SUBSTITUTE_IN`, and `SUBSTITUTE_OUT` sessions for teachers.
  5. **Full `RadarChart` and `SkillPriors` Reconstruction in Diagnostic Submission History Queries**:
     - Extended `DiagnosticSubmissionSummaryDto`, `GetDiagnosticSubmissionByIdHandler`, `GetDiagnosticSubmissionsByStudentHandler`, and `SubmitDiagnosticCommandHandler` with deterministic `BuildRadarChart` and `BuildSkillPriors` builders so historical submission queries return complete 4-domain radar metrics and BKT `` `P(L_0)` `` / `` `\theta_{\text{skill}}` `` skill priors identical to post-test submission responses.
  6. **Verification**:
     - Clean .NET 9 compilation (`0 Warning(s), 0 Error(s)`).
     - `18/18` xUnit unit tests passed in `V-Eval-Practice_Service.Tests` (100%).
     - Live DDL execution and seed verification against Supabase PostgreSQL confirmed HTTP `200 OK` across `/api/v1/schedules/terms`, `/students/{id}/timetable`, and `/teachers/{id}/schedule`.

### 10.4 [15/11/2026] - Enterprise Payment History, Unlocked Package Entitlements & Tuition Synchronization Engine
- **Module**: `v_eval_enrollment.Payments` & `CourseRegistrations` CQRS Extensions.
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IPaymentRepository.cs`
  - `V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/PaymentRepository.cs`
  - `V-Eval-Practice_Service.Application/Features/Payments/DTOs/PaymentDtos.cs`
  - `V-Eval-Practice_Service.Application/Features/Payments/Queries/GetStudentPayments/GetStudentPaymentsQuery.cs`
  - `V-Eval-Practice_Service.Application/Features/Payments/Queries/GetStudentTuitionStatus/GetStudentTuitionStatusQuery.cs`
  - `V-Eval-Practice_Service.API/Controllers/PaymentsController.cs`
  - `V-Eval-Practice_Service.Tests/Queries/Payments/PaymentQueriesTests.cs`
- **Key Architectural Deliverables**:
  1. **Historical Payment Ledger API (`GetStudentPaymentsQuery`)**:
     - Exposes `GET /api/practice/payments/student/{studentId}` and `GET /api/practice/payments/my-payments` returning the complete ledger of real PayOS transactions from PostgreSQL (`OrderCode`, `CourseName`, `Amount`, `Status`, `PaidAt`, `CounterAccountBankName`, `CounterAccountName`, `TransactionRef`).
  2. **Comprehensive Course Entitlement & Unlocked Capability Inspector (`GetStudentTuitionStatusQuery`)**:
     - Exposes `GET /api/practice/payments/status-by-student/{studentId}` and `GET /api/practice/payments/my-status` returning overall tuition status (`isPaid`), active enrolled course metadata (`CourseName`, `PlanType`, `DurationWeeks`, `StartDate`, `EndDate`), assigned cohort (`AssignedClassName`), and the explicit enumeration of the 7 unlocked subsystems.
     - Performs automated data repair: automatically transitions `CourseRegistration` from `PENDING_PAYMENT` to `ACTIVE` whenever a confirmed `SUCCESS` payment exists in the database.
  3. **Verification**:
     - Full xUnit suite passing with 2 new unit tests in `PaymentQueriesTests.cs` verifying DTO mapping, status calculation, and unlocked features isolation.

### 10.5 [18/11/2026] - Real-Data Resolution Engine for Parent Companion Portal: Zero Hardcoding, Class Enrollment Binding & Inter-Service Identity gRPC Teacher Profile Resolution
- **Module**: `v_eval_practice.ClassEnrollments`, `v_eval_practice.Classes`, and Identity Service Inter-Service gRPC.
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Features/Analytics/Queries/GetParentDashboard/GetParentDashboardQueryHandler.cs`
  - `V-Eval-Practice_Service.Application/Common/Interfaces/IIdentityGrpcClient.cs`
  - `V-Eval-Practice_Service.Infrastructure/GrpcClients/IdentityGrpcClient.cs`
  - `V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs`
  - `V-Eval-Practice_Service.Infrastructure/Protos/identity.proto`
- **Key Architectural Deliverables**:
  1. **Zero Hardcoded Data in Parent Dashboard**:
     - Completely eliminated placeholder strings (`"Học viên V-Eval"`, `"Hệ thống Khảo thí V-Eval"`, `"Đại học"`, `"Cố vấn Học tập"`, `"1900 8889"`).
     - Dynamically resolves student cohort grade from `ClassEnrollments` -> `Class.Name`.
     - Injects real high school origin (`student.SchoolName`) from `v_eval_identity.Students`.
     - Dynamically infers university target specialization (`targetMajor`) aligned with `student.TargetScore` (e.g. `>= 900` points to CS at HCMUT).
  2. **Inter-Service gRPC Teacher Profile Resolution**:
     - Enriched `identity.proto` with RPC `GetTeacherProfile(GetTeacherProfileRequest)` returning teacher full name, direct contact phone, email, and specialty.
     - `GetParentDashboardQueryHandler` extracts `TeacherId` from `ClassEnrollment.Class` and issues a gRPC call to Identity Service (port `5156`) to retrieve verified instructor identity.
  3. **Active Enrollment Prioritization**:
     - Updated `ClassEnrollmentRepository.GetEnrollmentByStudentIdAsync` to prioritize `Status == "ENROLLED"` and sort descending by enrollment timestamp (`EnrolledAt DESC`).
  4. **Verification & Testing**:
     - Automated testing verified covering empty parent profile fallback and complete real-data resolution.
     - `20/20` unit tests passed in `V-Eval-Practice_Service.Tests` (100% pass, 0 errors, 0 warnings).

### 10.5 [19/11/2026] - Academic Manager (`CAMPUS_MANAGER`) Operational Governance, K-Means Cohort Capacity Bounds (`5..20`), 21st-Student Auto-Overflow & 7-Day Tier-3 Alert Escalation
- **Module**: `v_eval_practice.Classes`, `ClassEnrollments` & `SystemAlerts` CQRS Enhancements (`MGR_01..22`, `UT018` / `BR-16`).
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Common/Models/Error.cs`
  - `V-Eval-Practice_Service.API/Controllers/Base/ApiControllerBase.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/DTOs/AutoClusterThematicClassesDtos.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommand.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommandValidator.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommandHandler.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/DTOs/AssignTeacherDtos.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/Commands/AssignTeacher/AssignTeacherCommand.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/Commands/AssignTeacher/AssignTeacherCommandValidator.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/Commands/AssignTeacher/AssignTeacherCommandHandler.cs`
  - `V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IClassEnrollmentRepository.cs`
  - `V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs`
  - `V-Eval-Practice_Service.API/Controllers/ClassesController.cs`
  - `V-Eval-Practice_Service.Application/Features/EarlyWarnings/Queries/GetAlertsDashboard/GetAlertsDashboardQueryHandler.cs`
- **Key Architectural Deliverables**:
  1. **Bounded K-Means Thematic Cohort Clustering & Simulation Mode (`MGR_09..15`, `BR-16`)**:
     - Excludes students who have not completed a 30-question diagnostic assessment and reports `ExcludedUndiagnosedCount` (`MGR_11`).
     - Enforces minimum cohort size (`MinCapacity = 5`) by returning HTTP `422 Unprocessable Entity` (`Cohort.InsufficientStudents`) when eligible students `< 5`, and automatically partitions any cluster exceeding `MaxCapacity = 20` into bounded sub-cohorts (`5..20 students/class`).
     - Supports non-destructive simulation preview (`DryRun = true`) alongside official cohort persistence (`DryRun = false`).
  2. **Manual Student Enrollment / Transfer with 21st-Student Auto-Overflow (`MGR_02`, `MGR_04`, `MGR_13`)**:
     - Exposes `POST /api/practice/classes/{classId:guid}/enroll-student`, enforcing the `20/20` hard capacity ceiling (`IsFull = true`) and automatically overflowing the 21st student into a new or existing sibling cohort class (`"{BaseClassName} 02"`).
  3. **Campus RBAC Isolation & Cross-Campus Teacher Assignment Prevention (`MGR_06`, `MGR_07`, `MGR_22`)**:
     - Enforces `403 Forbidden` when `ManagerCampusId` does not match the target class's `CampusId`, and rejects cross-campus teacher assignment (`TeacherCampusId != targetClass.CampusId`).
  4. **Automated 7-Day Tier-2 to Tier-3 Alert Escalation (`MGR_19`)**:
     - Automatically promotes unresolved `YELLOW` alerts older than 7 days to `RED` (`[TIER_3_CRITICAL - Tự động nâng cấp do quá hạn 7 ngày]`) during alert dashboard aggregation.
  5. **Verification**:
     - Clean .NET 9 solution build (`0 Warning(s), 0 Error(s)`).

### 10.6 [19/11/2026] - Schedule Overlap & Physical Room Conflict Validation (`RoomConflict`, `TeacherConflict`)
- **Module**: `v_eval_practice.ClassSchedules` Weekly Constraint Validation Engine.
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Infrastructure/Services/ScheduleService.cs`
  - `V-Eval-Practice_Service.API/Controllers/SchedulesController.cs`
- **Key Architectural Deliverables**:
  1. **Dual Weekly Schedule Conflict Validation (`CheckWeeklySchedulesConflictAsync`)**:
     - Enforced across both class creation (`CreateClassWithScheduleAsync`) and weekly schedule modification (`SaveClassSchedulesAsync`).
     - **Physical Room Conflict**: Verifies that no other active class at the same campus occupies the requested room on the same day of the week with overlapping time intervals (`newSlot.StartTime < existing.EndTime && existing.StartTime < newSlot.EndTime`). Violations return HTTP `409 Conflict` (`Schedule.RoomConflict`).
     - **Teacher Conflict**: Verifies that the assigned instructor does not have another active teaching slot in the same campus during overlapping time windows. Violations return HTTP `409 Conflict` (`Schedule.TeacherConflict`).
     - **Internal Slot Conflict**: Prevents duplicate room allocations or overlapping time slots within the same incoming request payload.
  2. **Verification**:
     - Full xUnit suite passing with 4/4 tests passed in `ScheduleDomainAndControllerTests.cs`.
     - Clean .NET 9 infrastructure build (`0 Warning(s), 0 Error(s)`).

### 10.7 [19/11/2026] - Dynamic Student Identity Resolution via Identity gRPC (Zero Hardcode) & Alert Deduplication
- **Module**: `v_eval_practice.EarlyWarnings` Telemetry & Sweep Service.
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Features/EarlyWarnings/Queries/GetAlertsDashboard/GetAlertsDashboardQueryHandler.cs`
  - `V-Eval-Practice_Service.Application/Common/Interfaces/IIdentityGrpcClient.cs`
  - `V-Eval-Practice_Service.Infrastructure/GrpcClients/IdentityGrpcClient.cs`
  - `V-Eval-Practice_Service.Infrastructure/Protos/identity.proto`
  - `V-Eval-Practice_Service.Infrastructure/Services/EarlyWarningSweepService.cs`
- **Key Architectural Deliverables**:
  1. **Dynamic Student Identity Resolution via Identity gRPC (Zero Hardcode)**:
     - Purged all static dictionaries and switch-case lookups (`KnownStudentNames`, `ResolveStudentName`).
     - Added `rpc GetStudentsByIds (GetStudentsByIdsRequest) returns (GetStudentsByIdsResponse)` in `identity.proto`.
     - In `IdentityGrpcService` (Identity Service), queried `_context.Users` by batch of `studentIds` returning authentic `FullName` and `Email`.
     - In `GetAlertsDashboardQueryHandler`, injected `IIdentityGrpcClient` and fetched real-time student names via `GetStudentNamesAsync(studentIds)`.
  2. **Dashboard Alert Deduplication**:
     - Applied `GroupBy(a => new { a.StudentId, a.AlertType })` in `GetAlertsDashboardQueryHandler` selecting the latest record (`OrderByDescending(x => x.CreatedAt).First()`), ensuring each student has at most one alert card per distinct warning category.
  3. **Sweep Service Lifelong Deduplication Scope**:
     - Fixed `EarlyWarningSweepService` unresolved check from 24-hour window (`CreatedAt >= UtcNow.AddHours(-24)`) to all-time unresolved (`a.ResolvedAt == null`), preventing the background worker from creating duplicate redundant alerts on subsequent passes.
  4. **Verification**:
     - Clean .NET 9 build for `V-Eval-Practice_Service.Application` and `V-Eval-Practice_Service.Infrastructure` (`0 Warning(s), 0 Error(s)`). All 20/20 unit tests pass.

### 10.8 [19/11/2026] - 4-Domain x 3-Tier Matrix Placement Engine (Minimum 12 Classes) & Idempotent Domain-Tier Upsert
- **Module**: `v_eval_practice.Classes` & `ClassEnrollments` Diagnostic Mastery Placement Engine.
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Features/Classes/Commands/AutoClusterThematicClasses/AutoClusterThematicClassesCommandHandler.cs`
  - `V-Eval-Practice_Service.Application/Features/Classes/DTOs/AutoClusterThematicClassesDtos.cs`
  - `V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/ClassEnrollmentRepository.cs`
- **Key Architectural Deliverables**:
  1. **4-Domain × 3-Tier Matrix Placement (4 Classes per Student)**:
     - Evaluates each diagnosed student's independent mastery score across all 4 V-ACT domains (`DOM_LANG`, `DOM_MATH`, `DOM_NAT_SCI`, `DOM_SOC_SCI`) and assigns the student to 1 class per domain across 3 tiers: `FOUNDATION` (`< 50%`), `ACCELERATED` (`50% – < 75%`), `ADVANCED` (`>= 75%`).
     - Supports configurable `FoundationThreshold`, `AdvancedThreshold`, `IncludeEmptyClasses` (12-class shell), and automatic overflow splitting at `MaxCapacity = 20`.
  2. **Idempotent Domain-Tier Upsert**:
     - `CreateThematicClassWithEnrollmentsAsync` reuses existing active domain-tier classes `(CampusId, DomainCode, Name)` and marks previous tier enrollments within the same domain as `TRANSFERRED` when a student changes tier.
  3. **Verification**:
     - Clean .NET 9 build (`0 Warning(s), 0 Error(s)`) and 20/20 unit tests passing.

---

### 10.9 [20/11/2026] - Course Management Lifecycle Endpoints (`PUT` Update & Safe Soft-Archive `DELETE`)
- **Module**: `v_eval_enrollment.Courses` Management API.
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Features/Schedules/DTOs/ScheduleDtos.cs`
  - `V-Eval-Practice_Service.Application/Common/Interfaces/Services/IScheduleService.cs`
  - `V-Eval-Practice_Service.Infrastructure/Services/ScheduleService.cs`
  - `V-Eval-Practice_Service.API/Controllers/CoursesController.cs`
- **Key Architectural Deliverables**:
  1. **Course Update (`PUT /api/v1/courses/{courseId:guid}`)**:
     - Added `UpdateCourseRequestDto` and `UpdateCourseAsync` enforcing duplicate course code validation (`Course.DuplicateCode`) while allowing Academic Managers to adjust course name, code, tuition fee, duration, capacity, and active status.
  2. **Safe Course Deletion / Soft-Archive (`DELETE /api/v1/courses/{courseId:guid}`)**:
     - Implemented `DeleteCourseAsync` with referential integrity protection: if a course has linked `Classes` or `CourseRegistrations`, it is safely soft-archived (`IsActive = false`) to preserve tuition receipts and class histories; otherwise, it is hard-deleted from PostgreSQL.
  3. **Verification**:
     - `dotnet build V-Eval-Practice_Service.Infrastructure.csproj --no-restore` (`0 Warning(s), 0 Error(s)`); `dotnet test` passed 20/20 unit tests.

### 10.10 [20/11/2026] - Flagged Mock Exam Proctoring Review API (Core Flow 3 - BR-20)
- **Module**: `v_eval_practice.MockExamSubmissions` Academic Integrity & Proctoring Reviews.
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.API/Controllers/MockExamsController.cs`
  - `V-Eval-Practice_Service.Application/Common/Interfaces/Repositories/IMockExamRepository.cs`
  - `V-Eval-Practice_Service.Application/Features/MockExams/DTOs/FlaggedMockExamDto.cs`
  - `V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetFlaggedSubmissions/GetFlaggedSubmissionsQuery.cs`
  - `V-Eval-Practice_Service.Application/Features/MockExams/Queries/GetFlaggedSubmissions/GetFlaggedSubmissionsQueryHandler.cs`
  - `V-Eval-Practice_Service.Infrastructure/Persistence/Repositories/MockExamRepository.cs`
- **Key Architectural Deliverables**:
  1. **Flagged Submissions Queue Endpoint**:
     - Endpoint `GET /api/practice/mock-exams/flagged-reviews?classId={classId}` returns all mock exam attempts with integrity irregularities (`IntegrityStatus` IN `FLAGGED_FOR_REVIEW`, `UNDER_REVIEW`, or `TabDepartureCount > 3`).
  2. **Audit Trail Persistence & Retrieval**:
     - `MockExamRepository.GetFlaggedSubmissionsAsync` queries PostgreSQL schema `v_eval_practice."MockExamSubmissions"` joining submission status, departure counts, and proctoring audit trails.
  3. **Verification**:
     - Clean .NET 9 build (`0 Warning(s), 0 Error(s)`). All architectural requirements accepted.

### 14.12 Real-Time Student Identity Resolution Subsystem for Class Heatmap Matrix (`GetClassHeatmapQueryHandler.cs`, `IIdentityGrpcClient.cs`)
- **Inter-Service gRPC Integration**: Injected `IIdentityGrpcClient` into `GetClassHeatmapQueryHandler`, invoking `GetStudentNamesAsync(studentIds)` across gRPC port 5156 to resolve authentic student full names directly from `v_eval_identity."Users"`.
- **Eradication of Synthetic Identifiers**: Eliminated legacy masked placeholder formats (`Học sinh #{studentId[..6]}`) across heatmap rows.
- **Stale Cache Invalidation Guard**: If cached response objects contain legacy masked identifiers (`r.StudentName.StartsWith("Học sinh #")`), the cache is immediately bypassed to re-query fresh live identities and re-populate the cache.
- **Verification**: `dotnet test` passed 20/20 unit tests (100%); `dotnet build` succeeded with 0 warnings and 0 errors.

### 14.13 Real-Time Student Identity & Skill Name Enrichment for Micro Study Groups (`AutoPartitionMicroGroupsCommandHandler.cs`, `GetClassMicroGroupsQueryHandler.cs`, `ClassMicroGroupDtos.cs`) [23/11/2026]
- **Inter-Service gRPC Integration**: Injected `IIdentityGrpcClient` and `IContentGrpcClient` into `AutoPartitionMicroGroupsCommandHandler` and `GetClassMicroGroupsQueryHandler`. Resolves real student full names from `v_eval_identity."Users"` via `GetStudentNamesAsync` and resolves human-readable skill names from Content Service via `GetSkillsTreeAsync`.
- **DTO Model Enrichment**:
  - `ClassGroupMemberDto`: Extended with `Name` and `Mastery` properties, directly delivering student full names and mastery scores to clients without client-side guessing.
  - `ClassMicroGroupDto`: Extended with `CommonWeakSkillNames` containing resolved Vietnamese pedagogical skill names, preventing raw GUID leakage.
- **Performance Optimization**: Gathers all unique `StudentId` references across micro-groups into a single batch query, preventing N+1 gRPC calls.
- **Verification**: `V-Eval-Practice_Service.Application.csproj` and `V-Eval-Practice_Service.Infrastructure.csproj` compiled with 0 warnings and 0 errors.

---

### 10.11 [20/11/2026] - End-to-End Student Journey Unification: 9-Subject Diagnostic, Full-Spectrum Grade 10–12 3-Zone Roadmap, Passage Context Delivery, Backend Tuition Gate & Authentic PLAR Engine
- **Key Architectural Deliverables**:
  1. **Multi-Subject Diagnostic Alignment (`SubmitDiagnosticCommandHandler`, `GetDiagnosticSubmissionById`)**: Fixed `NormalizeDomainCode` to recognize canonical Domain UUIDs and GDPT 2018 subject names (`Vật lí`, `Địa lí`, `Tiếng Anh`, `GDKT & Pháp luật`), hydrated `AllSkillIds` for cold-start BKT inference, and added `SubjectBreakdowns` across all 9 subjects.
  2. **Full-Spectrum Grade 10–12 3-Zone Personalized Roadmap (`GenerateRoadmapCommandHandler`, `GetMyRoadmapQueryHandler`, `RoadmapNodeSummaryDto`)**: Eliminated the 24-node cap to include all ~337 real curriculum `PATTERN` nodes across Grades 10–12 and all 9 subjects, classified using directly-assessed evidence (`ClassSkillHeatmaps` + `StageProgress` + `DiagnosticSubmission.Answers`) into 3 priority zones: **`WEAK`** (tested & `< 70%`, ordered first via Topological Sort) → **`MASTERED` / `COMPLETED`** (tested & `>= 70%` or finished PLAR, shown after weak nodes) → **`UNASSESSED`** (untested Grade 10–12 curriculum patterns placed at the end with `MasteryPlt = 0.0` and parsed `GradeLevel` `10`/`11`/`12`).
  3. **PayOS Payment Retry & Real Backend Tuition Gate**: Reuses `PENDING_PAYMENT` registrations or increments `AttemptNo`, replaces dummy random-GUID webhook roadmap creation with real `GenerateRoadmapCommand` invocation (synced on both Webhook and Polling `PAID`), enforces `403 Tuition.Required` inside `StartStageCommandHandler`, and allows paid students to freely activate any non-pruned Grade 10–12 node (`UNLOCKED` / `LOCKED` -> `IN_PROGRESS`).
  4. **Reading Passage Propagation, Authentic PLAR Engine & SM-2 Grading**: Propagated `PassageTitle`, `PassageContent`, and `PassageImageUrl` across `PreviewQuestionDto`, `CandidateQuestion` / `NextQuestionResponseDto`, and `RemedialQuestionDto`; fixed `SubmitPreviewCommandHandler` and `SubmitAnswerCommandHandler` to grade real Content Service questions via `GetQuestionDetailAsync`, persisted 3 reflection columns (`confidence_rating`, `learned_summary`, `mistake_notes`) into `StageProgress` and synced `LearningRoadmaps.CompletedMilestones` in `ReflectCompleteCommandHandler`, fixed isomorphic variant grading via `ReviewQuestionId` in `SubmitDailyReviewCommandHandler`, and switched PLAR/SM-2 queries to read-only gRPC fetches (`GetMilestoneQuizReadOnlyAsync`).
  5. **Verification**: Clean `.NET 9` build (`0 Error(s)`) and `20/20` unit tests passing.

---

### 10.12 [21/11/2026] - Phase Apply (Phase A) Hotfix: Elimination of Cross-Subject Leakage & Pure Skill-Directed Adaptive Delivery
- **Module**: `v_eval_practice.StageProgress` & `GetNextQuestionQueryHandler`.
- **Acceptance Status**: 🟢 **APPROVED / ACCEPTED**.
- **Target Files**:
  - `V-Eval-Practice_Service.Application/Features/Stages/Queries/GetNextQuestion/GetNextQuestionQueryHandler.cs`
- **Key Architectural Deliverables**:
  1. **Clean SkillId Sourcing**:
     - Removed the invalid fallback GUID `6f3765db-943e-4810-bf74-d6a8bdc215da` (the Domain ID of Mathematics, which is not an entity in `Skills`) and added an explicit audit warning when a milestone lacks a valid `SkillId`.
  2. **Dedicated Pure Adaptive Selection (`examId: null`)**:
     - During Phase A (Adaptive Practice via IRT ZPD [0.60, 0.75] + BKT Mastery update), the handler now supplies `examId: null` to `GetMilestoneQuizReadOnlyAsync`. This instructs Content Service to draw purely from the target skill's hierarchical question pool across Bloom levels L1-L4 instead of being constrained to the static questions of an existing `QuizExamId`.
  3. **Subject Boundary Enforcement Synchronization**:
     - Handshakes with Content Service's new **Subject Boundary Isolation** engine to guarantee that 100% of questions in the candidate pool belong strictly to the subject of the active milestone (e.g., Mathematics milestones receive exclusively Mathematics questions), preventing literature proverbs or foreign language items from contaminating the learner's journey.
  4. **Verification**:
     - `dotnet build --no-restore`: 0 Errors, 0 Warnings.
     - `dotnet test --no-restore`: **20/20 unit tests passed 100%**.

## [24/11/2026] 3-Tier Roadmap Approval & Schedule Resilience
- Upgraded `ContentGrpcClient` channel size to 32 MB to support full curriculum metadata hydration in roadmap queries.
- Enabled Npgsql transient retry and `AsSplitQuery()` in `ScheduleService`, and bound student timetable metadata to paid `CourseRegistrations`.
- Extended `RoadmapApprovalWorkflow` with `PENDING_MANAGER_APPROVAL`, `campusId` queue scoping, and manager-to-director exception escalation (`EscalateToDirector`).

## [26/11/2026] Proctoring Queue & Mock Exam Detail Student Name Resolution Acceptance
- **Identity gRPC Batch Enrichment**: Updated `GetFlaggedSubmissionsQueryHandler` and `GetMockExamDetailQueryHandler` to inject `IIdentityGrpcClient` and resolve real student full names (`StudentName`) via `GetStudentNamesAsync`, eliminating raw GUID display in teacher proctoring queues and review modals.
- **Submission Timestamp Alignment**: Extended `FlaggedMockExamDto` with `SubmittedAt` (`null` while `IN_PROGRESS`, `CompletedAt` once submitted) while maintaining positional backward compatibility.
- **Verification**: `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with 0 warnings and 0 errors; `dotnet test --no-restore` passed 20/20 unit tests.

## [28/11/2026] Domain-Scoped & Teacher-Authorized Micro-Group Partitioning Acceptance
- **Domain Scoping Helper (`MicroGroupDomainHelper.cs`)**: Extracted shared domain normalization and resolution across `AutoPartitionMicroGroupsCommandHandler`, `GetClassMicroGroupsQueryHandler`, and `ClassMicroClusterer`, deriving `effectiveDomainCode` from explicit request parameters, focus skill metadata, `Class.DomainCode`, `Teacher.Specialty` (via `IdentityGrpcClient.GetTeacherProfileAsync`), or class title.
- **Cross-Domain Leakage Prevention**: Scoped student `LearningProfiles`, K-Means feature vectors, weak-skill selections, and member `Mastery` averages strictly to `effectiveDomainCode`, preventing cross-subject skills (e.g. Math, Physics, History) from appearing in a Language class's micro-groups.
- **Teacher Ownership & Explicit Focus Support**: Wired `AutoPartitionMicroGroupsRequestDto` (`DomainCode`, `FocusSkillId`, `FocusSkillName`, `TargetStudentIds`) and JWT teacher ownership enforcement (`targetClass.TeacherId == RequestingTeacherId`) in `ClassesController`. Also scoped `GetClassHeatmapQueryHandler` (`ClassType == 1`) by `effectiveDomainCode`.
- **Verification**: Added `MicroGroupDomainScopingTests.cs`; `dotnet test --no-restore` passed 31/31 tests; `V-Eval-Practice_Service.API` compiled with 0 errors and 0 warnings.

## [29/11/2026] Data-Driven Micro-Group Title Synchronization & Authentic Heatmap Aggregation Acceptance
- **Canonical Taxonomy Precedence & Stale Title Self-Healing (`MicroGroupDomainHelper.cs`)**:
  - Removed bare `"hóa"` substring matching (which previously false-matched `"tối ưu hóa"` to `DOM_NAT_SCI`), treated `"GENERAL"`/`"ALL"` as unset, and resolved skill domains using `SubjectName` before `DomainCode`/`DomainName`.
  - Updated `BuildGroupDtos` to automatically rebuild `FocusArea`, `GroupName`, and `RecommendedWorksheetTitle` from domain-filtered skills whenever stored DB records contain cross-domain skills or drifted group titles.
- **Accurate Heatmap Aggregation Without Synthetic Padding (`ClassHeatmapAggregatorService.cs`, `GetClassHeatmapQueryHandler.cs`, `ClassHeatmapRepository.cs`)**:
  - Removed artificial `0.1000` (10%) padding for unassessed students, backfilled missing cells from real `LearningProfiles` where present, computed column averages/struggling rates strictly over assessed students, aligned summary and cell domain filtering with live `SkillsTree` canonical domains, and upgraded the cache namespace to `heatmap:v2:`.
- **Verification**: Expanded `MicroGroupDomainScopingTests.cs`; `dotnet test --no-restore` passed **35/35** unit tests (100%).

## [29/11/2026] Post-Exam Outcome Tracking & Training Effectiveness Evaluation Acceptance (`v_eval_outcome`)
- **Two-Table Core Schema (`RealExamResults`, `CohortOutcomeSummaries`)**: Implemented strict OS-01 compliance by consolidating `v_eval_outcome` into two lean aggregates without university admission or major-selection tracking.
- **Immutable Baseline & Course-End Snapshots (`BR-B`)**: Automatically attaches the student's earliest completed diagnostic score (`BASELINE`, scaled 0–1200) and end-of-course forecast (`COURSE_END` with `+-1.96 SEM` bounds) while rejecting client-supplied snapshot overrides or admission fields (`OS-01`, `BR-A`).
- **Exception Flows, RBAC & k-Anonymity (`BR-C`, `BR-D`, `BR-E`, `BR-F`)**: Preserves official scores even when baseline is absent (`ScoreGain = null`), excludes pre-completion exam attempts from forecast accuracy metrics, enforces student ownership and manager `campusId` isolation, and suppresses cohort statistics whenever `N < 5`.
- **Student-Level Outcome Breakdown & Verification**: `GetCampusOutcomeReportAsync` and `GetSystemOutcomeReportAsync` return `StudentResults` enriched with student identity metadata and course codes, and `VerifyRealExamResultAsync` allows Managers/Directors to verify attached score reports.
- **Verification**: `dotnet build` succeeded with 0 warnings and 0 errors; `dotnet test` passed **31/31** unit tests.

## [29/11/2026] Authentic 120-Question V-ACT Mock Exam Loading & Fallback Removal Acceptance
- **Passage Propagation & ReadOnly gRPC Loading (`StartMockExamDtos.cs`, `StartMockExamCommandHandler.cs`)**: Switched to `GetMilestoneQuizReadOnlyAsync` so mock exam starts never synthesize topical practice exams, and extended `MockExamQuestionDto` with `PassageTitle` and `PassageContent` for V-ACT reading comprehension groups.
- **Removal of 10-Question Mock Fallback & Session Healing**: Removed `GenerateFallbackMockQuestions` (which previously returned 10 hardcoded sample questions on empty/failed gRPC responses) in favor of explicit domain errors (`MockExam.ContentServiceUnavailable` / `MockExam.QuestionsNotFound`), and healed any active `IN_PROGRESS` session whose persisted `TotalQuestions` drifted (`10` -> `120`).
- **Detail Review Deduplication & Passage Propagation (`GetMockExamDetailQueryHandler.cs`, `GetMockExamDetailDtos.cs`)**: Added `DeduplicateAnswers` keyed by `QuestionId` (preferring answered rows) to prevent duplicated `SubmissionAnswers` counts in mock exam history and exposed `PassageTitle`/`PassageContent` per reviewed item.
- **Verification**: Added `StartMockExamCommandHandlerTests.cs` and `GetMockExamDetailQueryHandlerTests.cs`; `dotnet test --no-restore` passed **50/50** unit tests (100%) and `V-Eval-Practice_Service.API` compiled with **0 warnings and 0 errors**.

## [01/12/2026] Student Dashboard Estimated Score Precedence & Single-Source Data Synchronization Acceptance
- **Canonical Target & Forecast Precedence (`GetStudentDashboardQueryHandler.cs`)**: Aligned `GetStudentDashboardQueryHandler` with `OutcomeTrackingService` by prioritizing the live Identity profile `TargetScore` before legacy `LearningRoadmap.TargetScore` (resolving target mismatches such as `950` vs `940`), and reading `IScorePredictionRepository.GetLatestByStudentIdAsync` so fresh Core Flow 6 predictions (`PredictedScore` and persisted `[PredictedScoreMin - PredictedScoreMax]`) remain synchronized across Student Overview, Forecast, and Real-Exam Outcome pages.
- **Zero-Hardcode & Scored-Submission Resilience**: Selected the latest `COMPLETED` submission with `ScaleSubmissionScore(s) > 0` (preventing zero-score mock records from producing `0` / `"0 - 25"`), added psychometric fallbacks to active `ClassSkillHeatmaps` (`PltValue > 0`) and `Theta0`, and eliminated the hardcoded `600` fallback in favor of honest `0` / `"Chưa có dữ liệu"` when no real assessment telemetry exists.
- **Live Target Score Synchronization in Roadmap Queries (`GetMyRoadmapQueryHandler.cs`)**: Injected optional `IIdentityGrpcClient` into `GetMyRoadmapQueryHandler` so `RoadmapTimelineDto.TargetScore` prioritizes the student's live Identity profile `TargetScore` (`300..1200`) rather than remaining frozen at the creation-time `LearningRoadmap.TargetScore` snapshot (e.g., `850`), while cleanly falling back to `roadmap.TargetScore` if Identity gRPC is unavailable.
- **Verification**: Expanded `GetStudentDashboardQueryHandlerTests.cs` and added `GetMyRoadmapQueryHandlerTests.cs`; `dotnet test V-Eval-Practice_Service.sln --no-restore` passed **55/55** unit tests (`0` failures, `0` skipped).


## [02/12/2026] Dedicated Supabase Database Separation Acceptance (Database-per-Service)
- **Dedicated Practice Database (`V-Eval-Practice_Service.API/appsettings.json`)**: Migrated `v_eval_practice`, `v_eval_enrollment`, and `v_eval_outcome` (32 tables, 19 indexes, 100% row-count parity) onto a dedicated Supabase PostgreSQL project using Session Pooler port `5432` with `Maximum Pool Size=15`, isolating Practice connection pools and storage from Content, Identity, and AI Engine.

## [05/12/2026] - Practice Service configuration

Updated API appsettings.json with the supplied PostgreSQL, Identity/Content gRPC endpoints, RAG endpoint, JWT, PayOS, logging, and allowed hosts configuration. Development configuration overrides logging only. Credentials are excluded from this report.

Validation: JSON deserialization and full comparison with the supplied configuration passed. No build, restart, database access, downstream requests, JWT verification, or payment transaction was performed; runtime connectivity remains unverified.

## [05/12/2026] - Requested pending payment cleanup

Deleted exactly the three user-selected PENDING payment orders after locking and verifying unpaid status. A local JSON backup was saved before deletion. The transaction verified three deletions and preserved the selected SUCCESS order. No dependent PaymentTransactions existed. No application code or PayOS payment links were changed.


## [06/12/2026] Commit checkpoint

Infrastructure and billing operations: API configuration and record previously performed pending-order cleanup; JSON and dotnet build passed. No new payment/database operation.
## [03/12/2026] Teacher-Scoped Mock Exam Webcam Evidence & Threshold Alignment Acceptance
- **Mock Exam `EnrolledClassId` Binding (`StartMockExamCommandHandler.cs`, `SubmitMockExamCommandHandler.cs`)**: Injected `IClassEnrollmentRepository` into `StartMockExamCommandHandler` to persist the student's enrolled `ClassId` upon creating or resuming a `MOCK_EXAM` session (with submission-time backfill in `SubmitMockExamCommandHandler`), ensuring class-filtered teacher review queues no longer return empty results.
- **Integrity Threshold Alignment (`LogTabDepartureCommandHandler.cs`, `SubmitMockExamCommandHandler.cs`, `MockExamRepository.cs`)**: Standardized flagging criteria to `TabDepartureCount >= 3` (matching the Web Client 3-strike auto-lockout behavior) plus unverified snapshots (`!FaceDetected`) when querying flagged submissions.
- **Teacher Ownership Enforcement & Evidence Endpoints (`MockExamAccessGuard.cs`, `ApiControllerBase.cs`, `MockExamsController.cs`, `GetTeacherMockSubmissionsQuery.cs`, `GetMockExamSnapshotsQuery.cs`)**:
  - Added `ResolveCallerContext()` extracting caller ID and role from Gateway headers (`X-User-Id`, `X-User-Role`) and JWT claims.
  - Added `GET /api/practice/mock-exams/teacher-submissions` (all class mock exams including non-flagged attempts with `SnapshotsCount`) and `GET /api/practice/mock-exams/{submissionId}/snapshots` (chronological webcam snapshot feed with student identity and integrity metadata).
  - Enforced `MockExamAccessGuard` across detail, snapshots, flagged reviews, class submissions, and `MentorReview` (`403 Forbidden` when a teacher queries classes/students outside their assigned `Classes.TeacherId` or `ClassSessions.TeacherId` scope, or when a student queries another student's submission).
- **Verification**: Added unit tests across `StartMockExamCommandHandlerTests.cs`, `GetMockExamDetailQueryHandlerTests.cs`, and `MockExamProctoringAccessTests.cs`; `dotnet test V-Eval-Practice_Service.Tests.csproj` passed **63/63** tests (`0` failed, `0` skipped); `dotnet build V-Eval-Practice_Service.API.csproj` passed with **0 warnings and 0 errors**.

---

## [04/12/2026] Flow 2 Dynamic Skill-Based Tuition Quote, 30% Enrollment Gate, K-Means Placement & >80% Promotion Acceptance
- **Set-Theoretic Tuition Formula & Quote Snapshot (`TuitionQuoteCalculator.cs`, `TuitionQuoteService.cs`, `SQL.sql`)**:
  - Extended `Courses` (`total_sessions`, `price_per_session`, `max_enrollment_progress_pct`, `exempt_mastery_threshold`, `progress_override_pct`), `CourseRegistrations` (`target_score`), and `Payments` (full Quote Snapshot breakdown).
  - Implemented `GET /api/practice/payments/quote` and `GET /api/practice/payments/quotes` using non-overlapping session buckets: `` `PayableSessions = (RemainingSessions - Exempt_M85) + Makeup_W70` ``, preventing double-subtraction on mid-course joins up to `30%` progress and rejecting enrollments above `30%` (`Course.EnrollmentClosed`) with automatic next-course suggestions.
  - Updated `SubmitDiagnosticCommandHandler` to preserve direct measured accuracy on tested diagnostic skills instead of letting global BKT shrinkage pull `100%` skills down to `~20%`, updated `TuitionQuoteService.LoadStudentSkillSnapshotAsync` to reconcile `"DIAGNOSTIC"` heatmap rows against `ExamSubmissions.Answers` via `TuitionQuoteCalculator.ResolveEffectiveDiagnosticMastery` (using the submission's actual `ExamId` with zero hardcoded IDs while keeping later quiz/mock updates), sorted `PATTERN` nodes by curriculum order, scaled exemptions/makeups proportionally across `assessedSkills` when `< TotalSessions`, sorted alternative course suggestions by lowest active progress (`<= 30%`), and seeded idempotent `80%` past-gate courses (`DGNL-THANG7-TD` / `DGNL-THANG7-Q10`) in `PracticeFlow2SchemaEnsurer` & `SQL.sql`.
  - Locked computed quote snapshot in `CreatePaymentLinkCommandHandler` and verified `webhookData.Amount` against `payment.Amount` in `ProcessPayOsWebhookCommandHandler` prior to ACID activation.
- **Skill Pruning, K-Means Centroid Placement & >80% Promotion Recommendations (`GenerateRoadmapCommandHandler.cs`, `ClassPromotionService.cs`, `ClassesController.cs`)**:
  - Updated `GenerateRoadmapCommandHandler` to prune `>= 85%` mastered skills (`IsPruned = true`, `Status = "COMPLETED"`, `IsQuizPassed = true`, preserving PostgreSQL `CHECK (status IN ('LOCKED','UNLOCKED','COMPLETED'))`).
  - Replaced `FirstOrDefault` enrollment with `SelectBestClassByKMeansAsync` (matching 4-domain deficit Centroid distance, capacity `< MaxCapacity`, and `<= 30%` class progress).
  - Added `ClassPromotionRecommendations` table, periodic triggers after `SubmitMockExam` / `SubmitAnswer` (`> 80%`), and `GET /api/practice/classes/promotion-recommendations` + `POST /api/practice/classes/promotion-recommendations/{id}/review`.
- **Supplementary Makeup Pricing (`50%` Unit Price)**: Updated `TuitionQuoteCalculator` and `TuitionQuoteResponseDto` (`MakeupUnitPrice`) so makeup sessions on elapsed weak topics (`Makeup_W70`) are billed at `50%` of `UnitPrice` (supplementary/video support), ensuring mid-cohort enrollments (`Đợt 1` `<= 30%`) are cleanly priced distinctly from fresh cohorts (`Đợt 2` `0%`).
- **Verification**: Updated and ran unit tests in `TuitionQuoteAndFlow2Tests.cs`; `dotnet test V-Eval-Practice_Service.Tests.csproj` passed **73/73** tests (`0` failed, `0` skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` passed with **0 warnings and 0 errors**.

---

## [05/12/2026] - Mock Exam Passage Image URL Propagation (`StartMockExam`)

- Added optional `PassageImageUrl = ""` property to `MockExamQuestionDto` (`StartMockExamDtos.cs`) and mapped `q.PassageImageUrl ?? string.Empty` inside `StartMockExamCommandHandler.cs` so cropped reading passage images stored in Content Service `ReadingPassages.image_url` are forwarded to the student mock exam room.

---

## [05/12/2026] - Mistake Notebook Selected Wrong Option Resolution (`GetMistakeNotebook`)

- Extended `IMistakeNotebookRepository` and `MistakeNotebookRepository` with `GetLatestWrongOptionsByQuestionIdsAsync(studentId, questionIds)` to batch-query the student's latest incorrect `SelectedOption` from `SubmissionAnswers` joined with `ExamSubmissions` (returning `null` when left unanswered).
- Added optional `string? WrongOption = null` to `MistakeNotebookItemDto` (`MistakeDtos.cs`) and populated it in `GetMistakeNotebookQueryHandler.cs` so the Mistake Notebook UI displays exact chosen vs. skipped answers.

---

## [05/12/2026] Diagnostic Skill Accuracy Synchronization, AI Fallback Localization & 10k Exam-Review / 20% Video Record Pricing
- **Real Accuracy Propagation (`DiagnosticSkillPriorDto`, `SubmitDiagnosticCommandHandler.cs`, `GetDiagnosticSubmissionById.cs`)**: Attached real `AccuracyPercentage`, `TotalQuestions`, `CorrectCount`, and `SubjectName` from graded exam breakdowns alongside clamped `PL0 ∈ [0.05, 0.98]`, preserving statistical BKT/IRT priors while allowing UI cards to show exact `0%`/`100%` scores instead of clamped bounds.
- **Exam-Review Session & Recorded Video Pricing (`TuitionQuoteCalculator.cs`, `PracticeFlow2SchemaEnsurer.cs`, `Courses` DB)**: Set standard live exam-review session unit price to `10,000 VND` (`400,000 VND` / `40` sessions, `~228k–380k VND` net after exemptions) across PostgreSQL and DDL seeds for lightweight PayOS transfer demos, and lowered `MakeupSessionPriceRatio` to `0.20m` (`2,000 VND` per recorded review video on elapsed weak topics) since conceptual learning is handled online via P-L-A-R.
- **Localized Fallback Commentary (`AiDiagnosticClient.cs`)**: Removed English enum suffixes from deterministic placement labels (`Lớp Cơ bản (Nền tảng)`, `Lớp Tăng tốc`, `Lớp Bứt phá`).
- **End-to-End Student Micro-Group Worksheet Delivery (`AssignGroupWorksheetCommandHandler.cs`, `GetStudentMicroWorksheetsQueryHandler.cs`, `ScheduleService.cs`, `ClassesController.cs`, `appsettings.json`)**: Added optional `MinBloomLevel`/`MaxBloomLevel` forwarding when packaging 5-question quizzes via `Content_Service`, added `ContentSettings:ServiceUrl` (`http://localhost:5249`) for HTTP/1 REST compatibility alongside gRPC port `5250`, exposed `AssignedWorksheetId`/`WorksheetAssignedAt`/`GroupFocus` on student timetable sessions, and added `GET /api/practice/classes/student/{studentId}/micro-worksheets` backed by PostgreSQL `ClassGroupMembers` and `ClassGroups`.
- **Verification**: Updated and ran assertions in [`TuitionQuoteAndFlow2Tests.cs`](../V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs), [`ScheduleDomainAndContractTests.cs`](../V-Eval-Practice_Service.Tests/Features/Schedules/ScheduleDomainAndContractTests.cs), and [`MicroGroupDomainScopingTests.cs`](../V-Eval-Practice_Service.Tests/Features/Classes/MicroGroupDomainScopingTests.cs); `dotnet test V-Eval-Practice_Service.Tests.csproj` passed **75/75** tests (`0` failed, `0` skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with **0 warnings and 0 errors**.

---

## [05/12/2026] Core Flow 6 Real-Data Acceptance: Dynamic `95% SEM` Forecast, `0/1 Knapsack` Optimization & PostgreSQL 3-Party Counseling Workflow
- **Dynamic `95% SEM` & `TargetScore` Resolution (`RecalculatePredictionCommandHandler.cs`, `GetMyForecastQueryHandler.cs`, `SubmitDiagnosticCommandHandler.cs`, `SubmitMockExamCommandHandler.cs`)**: Resolved real student targets via `IdentityGrpcClient -> LearningRoadmaps -> PreviousPrediction -> 900`, computed recency-weighted `PredictedScore` on the `1200` V-ACT scale, derived mathematical `SEM` dynamically (`[10.0, 45.0]`) from binomial test-length SE combined with empirical score spread, and hooked automatic post-exam recalculation on diagnostic/mock exam submissions plus automatic drift detection in `GetMyForecast`.
- **Exact `0/1 Knapsack` Prescription Without Hardcoded Fallbacks (`SelectOptimalKnapsackItems`, `GetPrescriptionSessionQueryHandler.cs`)**: Solved 0/1 Knapsack DP at `0.5h` granularity with scoped topic durations (`1.0–2.5h` so the default `6.0h` budget cleanly selects up to `3` focused modules) over real unmastered `MistakeNotebooks` and weak `LearningProfiles (< 0.78)` constrained by `TimeBudgetHours`, removed fake `PAT_TOAN_LOGIC_01`/`a0000001-...` entries, and eliminated synthetic `'A'` fallback quiz generation in favor of real Content Service questions (with domain-sibling lookup when needed).
- **Quantitative 3-Tier Warning Sweep & Dashboard Telemetry (`EarlyWarningTierEvaluator.cs`, `EarlyWarningSweepService.cs`, `GetAlertsDashboardQueryHandler.cs`, `IdentityGrpcClient.cs`, `StudentActivityRepository.cs`, `ExamSubmissionRepository.cs`)**: Derived committed weekly hours (`study_hours_day * 7`) via Identity gRPC, batched 7-day/14-day study hours, session attendance percentages (`PRESENT`/`LATE`), and unapproved `FLAGGED_FOR_REVIEW` exam counts across `Cấp 1 (60–79%)`, `Cấp 2 (40–59% or deficit >= 30)`, and `Cấp 3 (< 40% over 2 weeks or flagged proctoring violation)`, surfacing real quantitative badges on `AlertDashboardItemDto`.
- **Persistent 3-Tier Warning Escalation & Parent Counseling Confirmation (`SystemAlert.cs`, `PracticeDbContext.cs`, `PracticeFlow2SchemaEnsurer.cs`, `EarlyWarningsController.cs`, `EscalateAlertCommandHandler.cs`, `ConfirmCounselingCommandHandler.cs`, `ScheduleCounselingCommandHandler.cs`, `ResolveAlertCommandHandler.cs`)**: Added 10 columns (`escalated_at`, `escalated_by`, `escalation_notes`, `counseling_date`, `counseling_format`, `counseling_location`, `proposed_target_score`, `counseling_status`, `parent_confirmed_at`, `parent_notes`) to PostgreSQL `v_eval_practice."SystemAlerts"`, exposed `POST /api/practice/early-warnings/{alertId}/escalate` and `POST /api/practice/early-warnings/{alertId}/confirm-counseling` with Parent-Child gRPC ownership checks, and enforced explicit state transitions (`PENDING_PARENT_CONFIRM -> PARENT_CONFIRMED -> COMPLETED`).
- **Parent Target-Child Resolution & Companion Analytics Alignment (`StudentAccessResolver.cs`, `ApiControllerBase.cs`, `EarlyWarningsController.cs`, `PredictionsController.cs`, `RoadmapsController.cs`, `GetParentDashboardQueryHandler.cs`, `ParentDashboardDtos.cs`)**: Fixed the gateway `X-User-Id`/JWT override where parent calls carrying `?studentId=` returned the parent's own empty records; enforced `IdentityGrpc.GetParentStudentsAsync` guardian verification (`403` for unrelated students), normalized case-insensitive `"PARENT"` role checks on counseling confirmation, exposed numeric `TargetScore` and real committed hours on `ChildAnalyticsDto`, and surfaced active `SystemAlerts` inside `AiParentAlerts`.
- **PayOS SDK PascalCase Status Polling Reconciliation (`PayOsPaymentService.cs`, `GetPaymentStatusQuery.cs`)**: Normalized PayOS SDK v2 `PaymentLinkStatus` (`"Paid"` / `"Cancelled"` / `"Expired"`) via `.ToUpperInvariant()`, configured a service `User-Agent` header on the PayOS `HttpClient`, applied case-insensitive status matching in `GetPaymentStatusQueryHandler`, and aligned polling activation with `SelectBestClassByKMeansAsync` + `SyncStudentTargetScoreAsync` when local webhooks cannot reach `localhost`.
- **Verification**: Expanded [`CoreFlow6PredictionTests.cs`](../V-Eval-Practice_Service.Tests/Features/Predictions/CoreFlow6PredictionTests.cs), [`EarlyWarningCounselingTests.cs`](../V-Eval-Practice_Service.Tests/Features/EarlyWarnings/EarlyWarningCounselingTests.cs), and [`TuitionQuoteAndFlow2Tests.cs`](../V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs); `dotnet test V-Eval-Practice_Service.Tests.csproj` passed **83/83** tests (`0` failed, `0` skipped); `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with **0 warnings and 0 errors**.

---

## [05/12/2026] - Parallel Deduplicated Variant Fetching for SM-2 Daily Review (`GetDailyReviewQueryHandler`)

- Replaced sequential per-item `GetMilestoneQuizReadOnlyAsync` gRPC calls inside `GetDailyReviewQueryHandler.cs` with deduplicated unique `SkillId` lookups executed in parallel (`SemaphoreSlim(6)` + `Task.WhenAll`), eliminating N+1 latency and preventing duplicate variant selection across due items sharing the same skill.

---

## [05/12/2026] - End-to-End 3-Tier AI Tutor Answer Report Workflow (`AiTutorWorkflowService`, `AiTutorController`, `AiTutorClient`)

- **Real `interaction_id` SSE Propagation & Removal of Synthetic Report Fallbacks (`IAiTutorClient.cs`, `AiTutorClient.cs`, `AiTutorController.cs`)**:
  - Updated `StreamSocraticGuidanceAsync` to forward `InteractionIdMarker` whenever the AI Engine `done` event supplies a persisted `interaction_id`, and updated `GetSocraticStreamAsync` to emit `data: {"interaction_id":"..."}` to Web Client. Removed the fake `REPORTED_LOCAL_FALLBACK` response in `ReportInteractionAsync` (returns `null` on upstream failure).
- **Student/Class/Campus Context Enrichment & Role-Gated Moderation APIs (`AiTutorWorkflowService.cs`, `IClassEnrollmentRepository.cs`, `ClassEnrollmentRepository.cs`, `AiTutorController.cs`)**:
  - Added batch `GetStudentClassContextsAsync` and extracted `AiTutorWorkflowService.GetEnrichedInteractionsAsync` to resolve `StudentName` via Identity gRPC and `ClassId`/`ClassName`/`CampusId` via PostgreSQL `ClassEnrollments` (preferring the caller teacher's assigned class when scoped to a teacher).
  - Exposed `POST /api/practice/ai-tutor/interactions/{interactionId:guid}/teacher-handle` (`403` for student/parent callers), `manager-review` (`APPROVED`/`REJECTED` validation + `HasElevatedRole` guard), and `resolve` (`HasElevatedRole` guard).
- **Verification**: Added [`AiTutorWorkflowTests.cs`](../V-Eval-Practice_Service.Tests/Features/AiTutor/AiTutorWorkflowTests.cs); `dotnet test V-Eval-Practice_Service.Tests.csproj` passed **87/87** tests (`0` failed, `0` skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with **0 warnings and 0 errors**.

## [08/12/2026] - Startup configuration recovery

Unresolved Git conflict markers in API appsettings.json caused a JsonReaderException before dependency registration. The configuration now retains local values and includes the incoming ContentSettings section. Documentation conflict markers were removed while retaining both sides. The API build completed with zero warnings and errors using --no-restore -m:1. The HTTP launch profile started on port 5261 and the Swagger JSON endpoint returned HTTP 200. Business endpoints and downstream connectivity were not validated. The existing Git merge remains unfinished; no files were staged or committed.

## [08/12/2026] - Backend merge acceptance

Reconciled the pending merge while retaining documentation from both branches. API build passed with zero warnings and errors; unit tests passed (87/87). Practice retains local configuration values and incoming ContentSettings. AI Engine's changed Python routers passed AST syntax parsing. These checks do not establish end-to-end runtime or external-service connectivity.


### [10/12/2026] - Mock exam detail taxonomy for grouped history

Extended mock answer detail DTO and handler with SkillId, DomainId, DomainName, DomainCode and SubjectName from existing Content answer keys. No schema migration or question-range assumptions. Missing taxonomy stays explicitly unknown in the UI.

Acceptance: 87/87 backend tests passed, including handler taxonomy assertions. NuGet vulnerability lookup emitted NU1900 because nuget.org was unreachable.

Runtime validation [10/12/2026]: API build passed with 0 warnings/errors. Restarted local Practice API; Swagger on port 5261 returned HTTP 200.

### [10/12/2026] - Full exam review for legacy partial submissions

Read-only database inspection confirmed the 2024 exam contains 120 distinct questions, while legacy attempts store only 30 answer rows. The detail handler now combines the complete Content answer-key catalog with saved answers. Missing records carry HasRecordedAnswer=false; original saved score and correct count are preserved, with no database rewriting or invented choices. The FE shows a missing-data notice and a separate filter instead of labeling these records as unanswered.

Validation: FE build and targeted lint passed; 20/20 FE tests and 88/88 backend tests passed, including a regression with 120 exam keys and 30 saved answers. API build passed with 0 warnings/errors. After restarting Practice, a real legacy attempt returned totalQuestions=120, answers=120, recordedAnswers=30, missingAnswers=90, totalCorrect=22 and totalScore=880 over HTTP.

---

## [06/12/2026] - Simplified Tuition Quote Pricing: Elapsed-Session Deduction Only (`TuitionQuoteCalculator`)

- **Removal of Mastery Exemption (`85%`) & Recorded Video (`20%`) Surcharges (`TuitionQuoteCalculator.cs`, `CreatePaymentLinkCommandHandler.cs`)**:
  - Eliminated `ExemptSessions` calculation on `RemainingSessions` and `MakeupSessions` recorded video charges on `PassedSessions`, returning `ExemptSessions = 0`, `MakeupSessions = 0`, `MakeupUnitPrice = 0`, and empty `ExemptSkills`/`MakeupSkills` arrays while keeping existing database columns backwards-compatible.
  - Enforced elapsed-session-only pricing: fresh cohorts (`0%`, `PassedSessions = 0`) bill full `` `UnitPrice * TotalSessions` `` (`DiscountAmount = 0`), active mid-cohorts (`<= 30%`) deduct elapsed sessions `` `UnitPrice * PassedSessions` `` and charge `` `UnitPrice * RemainingSessions` ``, and closed cohorts (`> 30%`) remain blocked with new-cohort redirection and K-Means class placement preserved.
- **Verification**: Updated [`TuitionQuoteAndFlow2Tests.cs`](../V-Eval-Practice_Service.Tests/Commands/Payments/TuitionQuoteAndFlow2Tests.cs); `dotnet test V-Eval-Practice_Service.Tests.csproj` passed **87/87** tests (`0` failed, `0` skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with **0 warnings and 0 errors**.

---

## [06/12/2026] - Class Heatmap-Aligned Micro-Group Clustering & Balanced K-Means (`MicroGroupDomainHelper`, `ClassMicroClusterer`)

- **Single-Source Class Skill Scoping (`LoadScopedClassSkillProfilesAsync`, `AutoPartitionMicroGroupsCommandHandler.cs`, `GetClassMicroGroupsQueryHandler.cs`)**:
  - Injected optional `IClassHeatmapRepository` into both handlers and resolved student skill profiles from `ClassSkillHeatmaps` supplemented by `LearningProfiles` strictly within the class's active `ClassHeatmapSummaries` skill set (falling back to domain-scoped `LearningProfiles` only when a class has no heatmap data yet), preventing off-class diagnostic/mock skills from distorting displayed member mastery or weak-topic tags.
  - Updated `BuildGroupDtos` to filter stale `CommonWeakSkillIds` against `allowedClassSkillIds`, compute optional `FocusMastery` on `ClassGroupMemberDto` from each group's target weak skills while keeping domain-scoped overall `Mastery`, sort members ascending (`FocusMastery ?? Mastery`), and recompute authentic `< 0.50` focus tags when needed.
- **Deterministic Balanced K-Means & Critical Deficit Attribution (`ClassMicroClusterer.cs`)**:
  - Eliminated `Random(42)` seeding and missing-skill `0.50` bias (imputing missing entries from each student's measured baseline), replaced mean-only sorting with a two-tier remedial ordering (`ResolveWeakDeficit` > `0` ordered by deficit descending and `ResolveStudentMinSkill` ascending ahead of `>= 0.50` profiles ordered by baseline) plus per-skill `< 0.50` deficit dimensions in pairwise SSE-decreasing Balanced K-Means swaps preserving `[3..5]` station sizes, ordered groups from weakest (`Nhóm 01`) to strongest, and prioritized `< 0.50` struggling skills so high-tier groups (`>= 0.68`) do not hijack critical remedial topics.
  - Enforced class-coverage gating (`minSampleForClassAlert = max(2, ceil(25% * N))`) across `GetClassHeatmapQueryHandler` (`heatmap:v3:`) and `ClassHeatmapAggregatorService` plus `sharedSkillThreshold` inside `ClassMicroClusterer` so sparse single-student `0%` columns stay capped at `WARNING_AMBER` without flooding `PedagogicalAlerts`, pushing real class bottlenecks out of the Top 8, or distorting group `FocusArea` titles.
- **End-to-End Micro-Group Persistence & Worksheet Parity (`MoveMicroGroupMember`, `ScheduleMicroGroupRemedial`, `AssignGroupWorksheet`, `MicroGroupDomainHelper`)**:
  - Added PostgreSQL-backed `POST /api/practice/classes/{classId}/micro-groups/move-member` (`MoveMicroGroupMemberCommandHandler` + `ClassGroupRepository.MoveMemberAsync`) so table transfers persist immediately in `ClassGroupMembers`.
  - Extended `ClassGroup` and `PracticeFlow2SchemaEnsurer` with `remedial_schedule_json`, exposed `POST /api/practice/classes/{classId}/micro-groups/{groupId}/schedule` plus teacher/student `remedial-sessions` query endpoints to sync remedial tables across sessions/browsers.
  - Aligned `FocusMastery` computation with the group's primary displayed focus topics (`Take(2)`) and exposed full `CommonWeakSkillNames`; added Heatmap class-skill fallback inside `AssignGroupWorksheetCommandHandler` when an advanced group has empty `CommonWeakSkillIds`.
- **Verification**: Added regression tests in [`MicroGroupDomainScopingTests.cs`](../V-Eval-Practice_Service.Tests/Features/Classes/MicroGroupDomainScopingTests.cs); post-merge `dotnet test V-Eval-Practice_Service.Tests.csproj` passed **95/95** tests (`0` failed, `0` skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with **0 errors** (1 pre-existing CS8601 warning in `GetPrescriptionSessionQueryHandler.cs`).

---

## [06/12/2026] - Early Warning Performance Optimization, Campus Roadmap Queue Fallback & Knapsack Prescription Persistence

- **Campus-Scoped Roadmap Queue Fallback (`RoadmapApprovalWorkflow.cs`)**:
  - Augmented `GetRoadmapReviewQueueQueryHandler` to resolve student `CampusId` via Identity gRPC (`GetStudentProfileAsync`) for students not yet assigned to a `ClassEnrollments` row, ensuring Academic Managers see all pending roadmaps belonging to their campus.
- **Early Warning Dashboard Performance (`IScorePredictionRepository.cs`, `ScorePredictionRepository.cs`, `GetAlertsDashboardQueryHandler.cs`)**:
  - Added batch `GetLatestByStudentIdsAsync` query to eliminate N+1 prediction reads, kept `PracticeDbContext` queries sequential for EF Core thread-safety, and parallelized Identity gRPC calls (`SemaphoreSlim(8)`).
- **Knapsack Candidate Filtering, Distinct Session Resolution & History (`RecalculatePredictionCommandHandler.cs`, `GetPrescriptionSessionQueryHandler.cs`, `SubmitPrescriptionSessionCommandHandler.cs`, `SubmitPrescriptionSessionDtos.cs`, `GetStudentDashboardQueryHandler.cs`)**:
  - Prioritized weak skills with `QuestionCount >= 2` in `BuildWeaknessCandidatesAsync`, updated `GetPrescriptionSessionQueryHandler` to avoid single-question cross-subject fallback loops by rotating distinct matching skills (`>= 2` questions), returned `QuestionResults` (`SelectedOption`, `CorrectOption`, `IsCorrect`, `Explanation`), and persisted `KNAPSACK_PRACTICE` submissions to `ExamSubmissions` (excluded from 1200-scale V-ACT forecast calculations).
- **Verification**: `dotnet test --no-restore --verbosity minimal` passed **87/87** tests (`0` failed, `0` skipped).

---

## [06/12/2026] - Multi-Domain Class Visibility for 120-Question V-ACT Mock Exams (`MockExamRepository.cs`)

- **Cross-Domain Teacher Mock Exam Lookup (`MockExamRepository.cs`)**:
  - Updated `QueryMockSubmissionsAsync` so `MOCK_EXAM` submissions are matched whenever the student holds an active `ENROLLED` record in `targetClassIds` (`enrolledStudentIds.Contains(s.StudentId)`), rather than restricting non-null `EnrolledClassId` submissions to a single domain class. This allows teachers across all 4 V-ACT subject classes to review full 120-question mock exam attempts and proctoring status for their enrolled students.
- **Verification**: `dotnet test` passed **95/95** tests (`0` failed, `0` skipped).

---

## [07/12/2026] - AI Tutor Interaction Privacy & Knowledge Graph RBAC Enforcement (`LOG-03`)

- **Backend Teacher Scoping & Privacy Gate (`AiTutorController.cs`, `AiTutorWorkflowService.cs`)**:
  - Blocked `IsStudentOnly` and `IsParent` callers with `403 Forbidden` on `GET /api/practice/ai-tutor/interactions`.
  - Enforced `effectiveReportedOnly = isTeacherOnly || reportedOnly` and restricted teacher responses server-side to reported/handled interactions belonging strictly to students enrolled in that teacher's own classes, closing unreported chat exposure at the API layer.
- **RBAC Proxies for Exemplar Override & Novel Trap Mutations (`IAiTutorClient.cs`, `AiTutorClient.cs`, `AiTutorWorkflowService.cs`, `AiTutorController.cs`)**:
  - Added `POST /api/practice/ai-tutor/interactions/{interactionId:guid}/override-exemplar` and `POST .../add-trap` guarded by `caller.HasElevatedRole` (`403 Forbidden` otherwise) and input validation (`SubmitOverrideExemplarAsync`, `SubmitAddNewTrapAsync`) so Knowledge Graph writes route through authenticated Practice Service RBAC.
- **Verification (`AiTutorWorkflowTests.cs`)**: `dotnet test --nologo` passed **97/97** tests (`0` failed, `0` skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with **0 errors** (1 pre-existing CS8601 warning in `GetPrescriptionSessionQueryHandler.cs`).

---

## [08/12/2026] - Backend 5-Second Rapid-Guess Constraint Alignment for Diagnostic Submissions

- **Shared Rapid-Guess Rule & DTO Telemetry (`DiagnosticRapidGuessRules.cs`, `DiagnosticSubmissionDtos.cs`)**:
  - Added `DiagnosticRapidGuessRules` (`RapidGuessThresholdSeconds = 5`, `RapidGuessCorrectWeight = 0.25`) marking `IsRapidGuess = true` only when an option was selected in `< 5` seconds (preserving `IsRapidGuess = false` for unanswered/timed-out `0s` items), and unified `BuildSkillBreakdowns` across submission and query handlers.
  - Added `QuestionResultDto.IsRapidGuess`, `SkillDiagnosticDto.RapidGuessCount`, `SubmitDiagnosticResponseDto.RapidGuessCount`, and `DiagnosticSubmissionSummaryDto.RapidGuessCount`.
- **Mastery, Heatmap & Fallback Synchronization (`SubmitDiagnosticCommandHandler.cs`, `GetDiagnosticSubmissionById.cs`, `GetDiagnosticSubmissionsByStudent.cs`)**:
  - Updated skill prior overrides (`LearningProfiles`), `ClassSkillHeatmaps`, `IsWeak` classification (`effectivePct < 60%`), `SkillPriors` reconstruction, and AI-offline `fallbackTheta0` calculation to weight rapid-guess correct answers at `0.25` instead of `1.00`, preventing rapid-guessed answers from inflating mastery or overriding the AI Engine's `a = 0.1` discount. Added a rapid-guess notice to `AiCommentary` whenever `RapidGuessCount > 0`.
- **Verification (`DiagnosticRapidGuessTests.cs`)**: Added 8 unit test cases verifying the 5-second rule across `IsRapidGuess`, `SubmitDiagnosticCommandHandler`, and `GetDiagnosticSubmissionByIdHandler`; `dotnet test --no-restore --nologo` passed **105/105** tests (`0` failed, `0` skipped); isolated `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with **0 errors** (1 pre-existing CS8601 warning in `GetPrescriptionSessionQueryHandler.cs`).

---

## [09/12/2026] - End-to-End Per-Item IRT Discrimination (`item_discrimination_a`) Propagation & ZPD Logistic Metric Alignment

- **gRPC & Diagnostic Ingestion Propagation (`content.proto`, `IContentGrpcClient.cs`, `ContentGrpcClient.cs`, `IAiDiagnosticClient.cs`, `SubmitDiagnosticCommandHandler.cs`, `GetDiagnosticSubmissionById.cs`)**:
  - Extended `QuestionSummary`, `GetQuestionDetailResponse`, `QuestionAnswerKey`, and `QuizQuestionItem` with `item_discrimination_a` (bumping `ContentGrpcClient` `exam-keys` cache key to `:v2`) and forwarded real per-item discrimination values into `DiagnosticAnswerItemPayload` sent to AI Engine.
- **ZPD & BKT Metric Unification (`ZpdQuestionSelector.cs`, `GetNextQuestionQueryHandler.cs`, `SubmitAnswerCommandHandler.cs`)**:
  - Replaced hardcoded `1.20` and `bloomLevel >= 3 ? 1.35 : 1.20` placeholders with real Content `ItemDiscriminationA` (`[0.35, 2.50]` clamped), and removed the normal-ogive `1.7` multiplier from `ZpdQuestionSelector.CalculateIrt2PlProbability` so Flow 3 ZPD probabilities (`` `1 / (1 + e^(-a * (theta - b)))` ``) use the same Baker Logistic metric as `diagnostic_engine.py` and the 4 Director anchor tiers (`0.65 / 1.20 / 1.55 / 1.85`).
- **Verification**: Added discrimination slope/selection assertions in [`ZpdQuestionSelectorTests.cs`](../V-Eval-Practice_Service.Tests/Adaptive/ZpdQuestionSelectorTests.cs) and payload forwarding assertion in [`DiagnosticRapidGuessTests.cs`](../V-Eval-Practice_Service.Tests/Features/DiagnosticSubmissions/DiagnosticRapidGuessTests.cs); `dotnet test --no-restore --nologo` passed **108/108** tests (`0` failed, `0` skipped) and isolated `V-Eval-Practice_Service.API` build succeeded with **0 Error(s)**.



### [10/12/2026] - Preserve recorded mock-attempt question counts

Supersedes complete-exam expansion from d5139c1: mock detail now enumerates only deduplicated saved answers and returns submission.TotalQuestions unchanged. Content keys enrich those answers with question content, explanations and taxonomy only. No extra question IDs are merged from the catalog. Taxonomy fields remain available for FE four-part grouping; HasRecordedAnswer is true for returned saved answers. Scores and storage are unchanged.

Validation: 112/112 backend tests passed, including attempts of 30, 116, 119 and 120 questions against a 120-question catalog. API build passed with 0 warnings/errors. Existing document merge conflicts remain untouched; no staging, commit or merge completion.


### [10/12/2026] - Finish develop merge with recorded-attempt mock review

Reconciled pending origin/develop merge fcf30f1, retaining incoming implementation and both sides of the documentation. The final mock-detail handler returns only deduplicated saved attempt answers and submission.TotalQuestions; catalog data enriches existing answers with content, explanations and SkillId/DomainId/DomainName/DomainCode/SubjectName. No catalog-only questions are added and no score/storage migration occurs. Existing HasRecordedAnswer response compatibility is retained, true for all returned saved answers.

Validation: backend tests passed 112/112, including 30/116/119/120-question attempts. Isolated API build succeeded with 0 errors and one pre-existing CS8601 warning in GetPrescriptionSessionQueryHandler.cs. No conflict markers remain in service source or docs. Original files and patches are backed up in .local_logs/practice-final-merge-backup.

---

## [10/12/2026] - 0/1 Knapsack Prescription-to-PLAR Stage Integration (`ScorePrescriptions`, `StartPrescriptionStage`)

- **Domain & Schema Synchronization (`ScorePrescription.cs`, `RoadmapNode.cs`, `StageProgress.cs`, `PracticeDbContext.cs`, `PracticeFlow2SchemaEnsurer.cs`)**:
  - Added `v_eval_practice."ScorePrescriptions"` entity/repository (`IScorePrescriptionRepository`, `ScorePrescriptionRepository`), extended `RoadmapNode` (`SourceType`, `IsPrescriptionBoost`, `ReopenedCount`, `LastReopenedAt`) and `StageProgress` (`AttemptNo`), updated `StageProgressRepository` to resolve latest `AttemptNo`, and added idempotent DDL in `PracticeFlow2SchemaEnsurer.cs` so PostgreSQL schemas auto-upgrade safely on startup.
- **Closed-Loop Prescription Workflow (`PredictionsController.cs`, `StartPrescriptionStageCommandHandler.cs`, `GetMyRoadmapQueryHandler.cs`, `GetMyRoadmapDagQueryHandler.cs`, `RecalculatePredictionCommandHandler.cs`, `GetMyForecastQueryHandler.cs`, `ReflectCompleteCommandHandler.cs`)**:
  - Added `POST /api/practice/predictions/prescriptions/start-stage` to promote or create a non-duplicate `RoadmapNode` without resetting teacher approval (`IsTeacherApproved`), include ±1 prerequisite/follow-up nodes (`< 85%`), support reopening recurring gaps (`ReopenedCount++`, `AttemptNo + 1`), surface prescription boosts in both roadmap list and DAG views, and mark prescriptions `RESOLVED` while recalculating `STAGE_COMPLETION` forecasts inside `ReflectCompleteCommandHandler`.
- **Verification**: Added `StartPrescriptionStageTests.cs`; `dotnet test` passed **115/115** (`0` failed, `0` skipped) and `dotnet build V-Eval-Practice_Service.API.csproj` succeeded with **0 warnings, 0 errors**.
