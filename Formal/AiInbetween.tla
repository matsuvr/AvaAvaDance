---- MODULE AiInbetween ----
EXTENDS Integers, FiniteSets

Frames == 0..8
Anchors == {1, 4, 7}
Interior == (2..6) \ Anchors
Guards == {2, 6}
Timeline(keys) == [f \in Frames |-> IF f \in Anchors THEN "authored" ELSE IF f \in keys THEN "generated"
                      ELSE IF f \in Guards THEN "guard" ELSE "empty"]
VARIABLES job, current, cache, staged, base, undo, redo, accelerated, derivative, lifetime
vars == <<job, current, cache, staged, base, undo, redo, accelerated, derivative, lifetime>>

Init == /\ job = "idle" /\ current = TRUE /\ cache = "empty" /\ lifetime = "open"
        /\ accelerated \in BOOLEAN /\ derivative \in {"missing", "verified", "invalid"}
        /\ staged = {} /\ base = Timeline({}) /\ undo = {} /\ redo = {}
Start == /\ job = "idle" /\ base = Timeline({}) /\ undo = {} /\ redo = {}
         /\ job' = "sampling" /\ current' = TRUE
         /\ UNCHANGED <<cache, staged, base, undo, redo>>
Load == /\ job = "sampling" /\ current /\ ~(accelerated /\ derivative = "verified")
        /\ IF cache = "ready"
              THEN /\ job' = "inference" /\ UNCHANGED cache
              ELSE /\ job' = "download" /\ cache' = "partial"
        /\ UNCHANGED <<current, staged, base, undo, redo>>
UseDerivative == /\ job = "sampling" /\ current /\ accelerated /\ derivative = "verified"
                 /\ job' = "inference" /\ cache' = "ready"
                 /\ UNCHANGED <<current, staged, base, undo, redo>>
Publish == /\ job = "download" /\ cache = "partial" /\ current
           /\ cache' = "ready" /\ job' = "inference"
           /\ UNCHANGED <<current, staged, base, undo, redo>>
Decode == /\ job = "inference" /\ current
          /\ \E keys \in SUBSET Interior:
                /\ Guards \subseteq keys /\ staged' = keys
          /\ job' = "prepared"
          /\ UNCHANGED <<current, cache, base, undo, redo>>
Invalidate == /\ job # "idle" /\ current
              /\ current' = FALSE
              /\ UNCHANGED <<job, cache, staged, base, undo, redo>>
Abort == /\ job # "idle"
         /\ job' = "idle" /\ staged' = {}
         /\ cache' = IF cache = "partial" THEN "empty" ELSE cache
         /\ UNCHANGED <<current, base, undo, redo>>
Commit == /\ job = "prepared" /\ current /\ cache = "ready"
          /\ base' = Timeline(staged) /\ undo' = staged /\ redo' = {}
          /\ job' = "idle" /\ staged' = {}
          /\ UNCHANGED <<current, cache>>
Undo == /\ job = "idle" /\ undo # {}
        /\ base' = Timeline({}) /\ redo' = undo /\ undo' = {}
        /\ UNCHANGED <<job, current, cache, staged>>
Redo == /\ job = "idle" /\ redo # {}
        /\ base' = Timeline(redo) /\ undo' = redo /\ redo' = {}
        /\ UNCHANGED <<job, current, cache, staged>>

Stop == /\ lifetime = "open" /\ lifetime' = "stopping" /\ current' = FALSE
        /\ UNCHANGED <<job, cache, staged, base, undo, redo>>
Drain == /\ lifetime = "stopping" /\ UNCHANGED <<accelerated, derivative>>
         /\ IF job # "idle" THEN Abort /\ UNCHANGED lifetime
               ELSE /\ lifetime' = "closed" /\ cache' = "empty"
                    /\ UNCHANGED <<job, current, staged, base, undo, redo>>
Next == /\ UNCHANGED <<accelerated,derivative>>
        /\ (\/ /\ lifetime = "open" /\ UNCHANGED lifetime
               /\ (Start \/ Load \/ UseDerivative \/ Publish \/ Decode \/ Invalidate \/ Abort \/ Commit \/ Undo \/ Redo)
            \/ Stop \/ Drain \/ (lifetime = "closed" /\ UNCHANGED vars))
Spec == Init /\ [][Next]_vars /\ WF_vars(Drain)
PreservesKeys == /\ \A f \in Anchors : base[f] = "authored"
                 /\ \A f \in Frames \ Interior : base[f] = Timeline({})[f]
                 /\ (undo # {} => \A f \in Guards : base[f] = "generated")
AtomicHistory == /\ base = Timeline(undo) /\ (redo # {} => base = Timeline({}))
                 /\ (job # "idle" => base = Timeline({}) /\ redo = {})
CacheIntegrity == /\ (job \in {"inference", "prepared"} => cache = "ready")
                  /\ (cache = "partial" => job = "download")
                  /\ (job = "idle" => staged = {})
ReleasedBeforeClose == lifetime = "closed" => job = "idle" /\ cache = "empty"
ShutdownDrains == (lifetime = "stopping") ~> (lifetime = "closed")
====
