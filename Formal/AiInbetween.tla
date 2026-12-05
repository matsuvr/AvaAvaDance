---- MODULE AiInbetween ----
EXTENDS Integers, FiniteSets

Frames == 0..8
Anchors == {1, 4, 7}
Interior == (2..6) \ Anchors
VARIABLES job, current, cache, staged, layer, undo, redo, accelerated, derivative
vars == <<job, current, cache, staged, layer, undo, redo, accelerated, derivative>>

Init == /\ job = "idle" /\ current = TRUE /\ cache = "empty"
        /\ accelerated \in BOOLEAN /\ derivative \in {"missing", "verified", "invalid"}
        /\ staged = {} /\ layer = {} /\ undo = {} /\ redo = {}
Start == /\ job = "idle" /\ layer = {} /\ undo = {} /\ redo = {}
         /\ job' = "sampling" /\ current' = TRUE
         /\ UNCHANGED <<cache, staged, layer, undo, redo>>
Load == /\ job = "sampling" /\ current /\ ~(accelerated /\ derivative = "verified")
        /\ IF cache = "ready"
              THEN /\ job' = "inference" /\ UNCHANGED cache
              ELSE /\ job' = "download" /\ cache' = "partial"
        /\ UNCHANGED <<current, staged, layer, undo, redo>>
UseDerivative == /\ job = "sampling" /\ current /\ accelerated /\ derivative = "verified"
                 /\ job' = "inference" /\ cache' = "ready"
                 /\ UNCHANGED <<current, staged, layer, undo, redo>>
Publish == /\ job = "download" /\ cache = "partial" /\ current
           /\ cache' = "ready" /\ job' = "inference"
           /\ UNCHANGED <<current, staged, layer, undo, redo>>
Decode == /\ job = "inference" /\ current
          /\ \E keys \in SUBSET Interior:
                /\ keys # {} /\ staged' = keys
          /\ job' = "prepared"
          /\ UNCHANGED <<current, cache, layer, undo, redo>>
Invalidate == /\ job # "idle" /\ current
              /\ current' = FALSE
              /\ UNCHANGED <<job, cache, staged, layer, undo, redo>>
Abort == /\ job # "idle"
         /\ job' = "idle" /\ staged' = {}
         /\ cache' = IF cache = "partial" THEN "empty" ELSE cache
         /\ UNCHANGED <<current, layer, undo, redo>>
Commit == /\ job = "prepared" /\ current /\ cache = "ready"
          /\ layer' = staged /\ undo' = staged /\ redo' = {}
          /\ job' = "idle" /\ staged' = {}
          /\ UNCHANGED <<current, cache>>
Undo == /\ job = "idle" /\ undo # {}
        /\ layer' = {} /\ redo' = undo /\ undo' = {}
        /\ UNCHANGED <<job, current, cache, staged>>
Redo == /\ job = "idle" /\ redo # {}
        /\ layer' = redo /\ undo' = redo /\ redo' = {}
        /\ UNCHANGED <<job, current, cache, staged>>

Next == /\ UNCHANGED <<accelerated,derivative>>
        /\ (Start \/ Load \/ UseDerivative \/ Publish \/ Decode \/ Invalidate \/ Abort \/ Commit \/ Undo \/ Redo)
Spec == Init /\ [][Next]_vars
PreservesKeys == /\ layer \subseteq Frames /\ layer \subseteq Interior
                 /\ layer \cap Anchors = {}
AtomicHistory == /\ layer = undo /\ (redo # {} => layer = {})
                 /\ (job # "idle" => layer = {} /\ redo = {})
CacheIntegrity == /\ (job \in {"inference", "prepared"} => cache = "ready")
                  /\ (cache = "partial" => job = "download")
                  /\ (job = "idle" => staged = {})
====
