--------------------------- MODULE MotionSuggestion ---------------------------
VARIABLES form, worker, encoder, denoiser, current, history, base, stopped, request, gpuRequested
vars == <<form, worker, encoder, denoiser, current, history, base, stopped, request, gpuRequested>>
Loading == {"encoder", "denoiser", "infer"}
RequestIds == {1, 2}

Init == /\ form = "closed" /\ worker = "idle"
        /\ encoder = FALSE /\ denoiser = "none" /\ gpuRequested = TRUE /\ current = FALSE
        /\ history = "none" /\ base = "original" /\ stopped = FALSE /\ request = 0

Open == /\ form = "closed" /\ ~stopped /\ form' = "input" /\ current' = TRUE
        /\ UNCHANGED <<worker, encoder, denoiser, history, base, stopped, request>>

Start == /\ form \in {"input", "preview"} /\ current /\ worker = "idle"
         /\ form' = "waiting"
         /\ gpuRequested' \in BOOLEAN
         /\ worker' = IF ~encoder THEN "encoder"
                       ELSE IF gpuRequested' # gpuRequested \/ denoiser = "none" THEN "denoiser" ELSE "infer"
         /\ request' \in RequestIds \ {request}
         /\ denoiser' = IF gpuRequested' # gpuRequested THEN "none" ELSE denoiser
         /\ UNCHANGED <<encoder, current, history, base, stopped>>

LoadEncoder == /\ worker = "encoder" /\ worker' = "denoiser" /\ encoder' = TRUE
               /\ UNCHANGED <<form, denoiser, current, history, base, stopped, request>>
LoadDenoiser == /\ worker = "denoiser" /\ worker' = "infer" /\ denoiser' \in (IF gpuRequested THEN {"gpu", "cpu"} ELSE {"cpu"})
                /\ UNCHANGED <<form, encoder, current, history, base, stopped, request>>
Infer == /\ worker = "infer" /\ worker' = "result"
         /\ UNCHANGED <<form, encoder, denoiser, current, history, base, stopped, request>>

Fail == /\ worker \in Loading /\ worker' = "idle" /\ form' = "input"
        /\ UNCHANGED <<encoder, denoiser, current, history, base, stopped, request>>

Receive == /\ form = "waiting" /\ current /\ worker = "result"
           /\ worker' = "idle" /\ form' = "retarget"
           /\ UNCHANGED <<encoder, denoiser, current, history, base, stopped, request>>
Retarget(outcome) == /\ form = "retarget" /\ current /\ form' = outcome
                     /\ UNCHANGED <<worker, encoder, denoiser, current, history, base, stopped, request>>
EditInput == /\ form = "preview" /\ form' = "input"
             /\ UNCHANGED <<worker, encoder, denoiser, current, history, base, stopped, request>>

Close == /\ form # "closed" /\ form' = "closed" /\ current' = FALSE
         /\ worker' = IF worker \in Loading THEN "cancelled" ELSE IF worker = "cancelled" THEN worker ELSE "idle"
         /\ UNCHANGED <<encoder, denoiser, history, base, stopped, request>>
Cancel(id) == IF id = request THEN Close ELSE UNCHANGED vars
Retire == /\ UNCHANGED gpuRequested /\ worker = "cancelled" /\ worker' = "idle"
          /\ UNCHANGED <<form, encoder, denoiser, current, history, base, stopped, request>>

Apply == /\ form = "preview" /\ current /\ history = "none"
         /\ form' = "closed" /\ current' = FALSE /\ history' = "done" /\ base' = "generated"
         /\ UNCHANGED <<worker, encoder, denoiser, stopped, request>>
Undo == /\ form = "closed" /\ base = "generated" /\ history' = "undone" /\ base' = "original"
        /\ UNCHANGED <<worker, encoder, denoiser, form, current, stopped, request>>
Redo == /\ form = "closed" /\ history = "undone" /\ history' = "done" /\ base' = "generated"
        /\ UNCHANGED <<worker, encoder, denoiser, form, current, stopped, request>>

Shutdown == /\ ~stopped /\ stopped' = TRUE /\ form' = "closed" /\ current' = FALSE
            /\ worker' = IF worker \in Loading \cup {"cancelled"} THEN "cancelled" ELSE "idle"
            /\ UNCHANGED <<encoder, denoiser, history, base, request>>
Dispose == /\ UNCHANGED gpuRequested /\ stopped /\ worker = "idle" /\ (encoder \/ denoiser # "none")
           /\ encoder' = FALSE /\ denoiser' = "none"
           /\ UNCHANGED <<form, worker, current, history, base, stopped, request>>

Fallback == /\ worker = "infer" /\ denoiser = "gpu"
            /\ denoiser' = "cpu"
            /\ UNCHANGED <<worker, form, encoder, current, history, base, stopped, request>>

Advance == Open \/ Fallback \/ LoadEncoder \/ LoadDenoiser \/ Infer \/ Fail \/ Receive
        \/ Retarget("preview") \/ Retarget("input") \/ EditInput \/ Close \/ Retire
        \/ (\E id \in RequestIds : Cancel(id))
        \/ Apply \/ Undo \/ Redo \/ Shutdown \/ Dispose
        \/ (form \in {"closed", "input", "preview"} /\ UNCHANGED vars)
Next == Start \/ (Advance /\ UNCHANGED gpuRequested)
Spec == Init /\ [][Next]_vars /\ WF_vars(Retire) /\ WF_vars(Dispose)

NoEditsBeforeApply == base = IF history = "done" THEN "generated" ELSE "original"
Exclusive == /\ (worker \in Loading \cup {"result"} => form = "waiting" /\ current)
             /\ (form \in {"retarget", "preview"} => worker = "idle" /\ current)
             /\ (form = "closed" => ~current)
ModelOrder == /\ (denoiser # "none" => encoder)
              /\ (worker = "infer" => encoder /\ denoiser # "none" /\ (denoiser = "gpu" => gpuRequested))
StaleCancelDoesNotInterrupt == \A id \in RequestIds : (id # request /\ Cancel(id)) => worker' = worker
IgnoreStaleCancel == [][StaleCancelDoesNotInterrupt]_vars
ShutdownDrains == stopped ~> (worker = "idle" /\ ~encoder /\ denoiser = "none")
=============================================================================
