# Architecture

## Context

```mermaid
flowchart LR
  guardian([Guardian on a phone]) -->|applies, pays, prints the slip| bd[Bhorti Desk]
  staff([School office staff]) -->|sessions, review, reports| bd
  gate([Anyone at the school gate]) -->|scans the slip QR| bd
  bd -->|demo: writes to the log| sms[(SMS provider)]
  bd -->|sandbox only| pay[(Payment gateway)]
```

## Containers

```mermaid
flowchart LR
  browser[Browser: React 19 app] -->|HTTPS /api| web[nginx: static files and /api proxy]
  web --> api1[ASP.NET Core API]
  web -.->|two-backends profile| api2[ASP.NET Core API, second copy]
  api1 --> db[(PostgreSQL 17)]
  api2 --> db
  worker[Season worker inside each API] -->|advisory lock: one at a time| db
```

Everything that matters lives in PostgreSQL. An API process keeps nothing in memory that another process needs, which is why two copies can share one database.

## Data

```mermaid
erDiagram
  admission_sessions ||--o{ admission_classes : "holds"
  admission_classes ||--o| class_rules : "fee and age rule"
  admission_classes ||--o{ seat_holds : "seats"
  admission_classes ||--o{ waitlist_entries : "line"
  seat_holds ||--o| applicant_details : "form"
  seat_holds ||--o{ application_documents : "photo, certificate"
  seat_holds ||--o{ payments : "attempts"
  seat_holds ||--o| application_reviews : "office decision"
  seat_holds ||--o{ notices : "events"
  waitlist_entries |o--o| seat_holds : "offered hold"
  guardians ||--o{ students : "owns (sign-in mode)"
```

Seat counts are never stored. A class's taken seats are its CONFIRMED holds plus its HELD holds whose time has not passed, counted when asked.

## Apply

```mermaid
sequenceDiagram
  participant G as Guardian
  participant A as API
  participant D as PostgreSQL
  G->>A: POST /classes/{id}/holds (X-Student-Id)
  A->>D: quick look: full? (no lock, can only say "full")
  A->>D: begin; select ... for update on the class row
  A->>D: window open? expire old holds; offer freed seats to the line first
  A->>D: already holding? anyone still waiting? count taken seats
  A->>D: insert HELD with expiry from the database clock; commit
  A-->>G: 201 with expiresAt and serverTime
```

## Pay

```mermaid
sequenceDiagram
  participant G as Guardian
  participant A as API
  participant S as Sandbox gateway page
  participant D as PostgreSQL
  G->>A: POST /applications/{id}/payments + Idempotency-Key
  A->>D: details saved? insert payment PENDING (same key returns the same row)
  A-->>G: hostedPageUrl
  G->>S: Pay (sandbox)
  S->>A: POST /payments/callback, body + X-Signature (HMAC-SHA256)
  A->>A: check signature in constant time, check amount
  A->>D: lock class, lock payment; HELD and not expired? CONFIRMED : LATE
  A-->>G: stamp lands on the token
```

## Waiting list offer

```mermaid
sequenceDiagram
  participant W as Season worker (any backend)
  participant D as PostgreSQL
  W->>D: pg_try_advisory_lock: only one worker runs a round
  loop each class with people waiting
    W->>D: lock the class row; stop here if the class or its session is closed
    W->>D: mark holds whose time passed; free = total - taken
    W->>D: first `free` WAITING entries, oldest first
    W->>D: insert a HELD hold for each, mark OFFERED, write the notice
  end
  W->>D: pg_advisory_unlock
```

If the worker is not running, the same offer step runs inside every apply and every "my waiting list" request, so nobody waits on a sleeping worker. Each class has its own short transaction: one that is busy or fails is left for the next round and never stops the others.

## Decisions

### ADR 1: lock the class row instead of retrying on conflicts
Every request for a class waits its turn at `select ... for update` on that class row. Optimistic retries would make hundreds of people collide on the last seat and retry again and again; SERIALIZABLE would fail many transactions in a rush. A row lock gives everyone one clear answer, and it only blocks requests for the same class.

### ADR 2: count seats instead of storing them
A stored counter needs something to decrease it when a hold expires, and if that job is late the seat stays lost. Counting CONFIRMED plus unexpired HELD rows at read time makes a seat free the instant its time passes, with nothing to keep in sync.

### ADR 3: an advisory lock for the background worker
With two backends, two workers would offer the same freed seat twice. `pg_try_advisory_lock` lets exactly one worker run a round; the other skips it. The offer itself still runs under the class row lock, so even two offers at once could not overfill a class.

### ADR 4: HMAC for slip codes and payment callbacks
A slip code is the hold id plus a truncated HMAC of it. Anyone can read it; nobody without the secret can make a new one, and a changed character fails the check. Payment callbacks carry an HMAC of the exact body, compared in constant time, so a forged "paid" message is refused.

### ADR 5: what an application needs, and when
The class's age rule is checked when the details are saved, so the fee can be paid only after that. Documents can come later, because ten minutes is short on a phone; the office cannot verify until the details, the photo and the certificate are all there. The guardian can correct them until the office decides. The hold row is locked while they are saved, so a decision cannot slip in between.

### ADR 6: two staff roles
Officers review applications and read reports. Admins also run the setup: classes, sessions, fees, accounts and the audit log. Accounts are disabled, never deleted, so every line of the audit log keeps its author.

### ADR 7: new features on new endpoints
The eight original endpoints are a frozen contract. Sign-in, rate limits and the cooldown are off by default, and every newer feature lives on its own path, so the original tests pass unchanged on default settings.
