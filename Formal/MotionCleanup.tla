---- MODULE MotionCleanup ----
EXTENDS Naturals

VARIABLES phase, version, pending, ready, proposal, preview, history, layers
vars == <<phase, version, pending, ready, proposal, preview, history, layers>>
Targets == {"leftArm", "rightArm", "leftLeg", "rightLeg", "torso"}
Init == /\ phase = "closed" /\ version = 0 /\ pending = {} /\ ready = 0
        /\ proposal = {} /\ preview = "document" /\ history = 0 /\ layers = {}

Request == /\ phase \in {"closed", "editing", "failed"} /\ version < 3
           /\ phase' = "editing" /\ version' = version + 1
           /\ pending' = pending \cup {version'} /\ ready' = 0
           /\ proposal' = {} /\ preview' = "document" /\ UNCHANGED <<history, layers>>

Finish(job) == /\ job \in pending /\ pending' = pending \ {job}
               /\ IF phase = "editing" /\ job = version
                  THEN /\ ready' = job /\ proposal' \in SUBSET Targets
                  ELSE UNCHANGED <<ready, proposal>>
               /\ UNCHANGED <<phase, version, preview, history, layers>>

Fail == /\ phase = "editing" /\ (version \in pending \/ ready = version)
        /\ pending' = pending \ {version} /\ phase' = "failed"
        /\ ready' = 0 /\ proposal' = {} /\ preview' = "document"
        /\ UNCHANGED <<version, history, layers>>

Show == /\ phase = "editing" /\ ready = version
        /\ preview' \in {"document", "original", "corrected"}
        /\ UNCHANGED <<phase, version, pending, ready, proposal, history, layers>>

Invalidate == /\ phase = "editing" /\ phase' = "invalid" /\ ready' = 0 /\ preview' = "document"
              /\ proposal' = {} /\ UNCHANGED <<version, pending, history, layers>>
Cancel == /\ phase \in {"editing", "invalid", "failed"} /\ phase' = "closed" /\ ready' = 0 /\ preview' = "document"
          /\ proposal' = {} /\ UNCHANGED <<version, pending, history, layers>>

Apply == /\ phase = "editing" /\ ready = version
         /\ phase' = IF proposal = {} THEN "closed" ELSE "applied"
         /\ ready' = 0 /\ preview' = "document"
         /\ history' = IF proposal = {} THEN 0 ELSE 1
         /\ layers' = proposal /\ UNCHANGED <<version, pending, proposal>>

Undo == /\ phase = "applied" /\ phase' = "undone" /\ history' = 0 /\ layers' = {}
        /\ UNCHANGED <<version, pending, ready, proposal, preview>>

Redo == /\ phase = "undone" /\ phase' = "applied" /\ history' = 1 /\ layers' = proposal
        /\ UNCHANGED <<version, pending, ready, proposal, preview>>

Done == phase = "closed" /\ version = 3 /\ pending = {}
Next == Request \/ (\E job \in pending : Finish(job)) \/ Fail \/ Show \/ Invalidate \/ Cancel
        \/ Apply \/ Undo \/ Redo \/ (Done /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
CurrentPreview == /\ ready # 0 => phase = "editing" /\ ready = version
                  /\ preview # "document" => phase = "editing" /\ ready = version
                  /\ phase = "editing" => (ready = version) = (version \notin pending)
                  /\ phase = "failed" => proposal = {} /\ ready = 0 /\ preview = "document"
Completion == [][\A job \in pending : Finish(job) =>
    IF phase = "editing" /\ job = version THEN ready' = job
    ELSE UNCHANGED <<phase, ready, proposal, preview, history, layers>>]_vars
AtomicHistory == IF phase = "applied" THEN history = 1 /\ layers = proposal /\ layers # {}
                 ELSE history = 0 /\ layers = {}
OnlyCurrent == [][(phase # "undone" /\ history' > history =>
                   phase = "editing" /\ ready = version /\ phase' = "applied")]_vars
====
