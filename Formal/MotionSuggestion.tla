--------------------------- MODULE MotionSuggestion ---------------------------
VARIABLES form, worker, encoder, denoiser, current, history, layer, base, stopped, request
vars == <<form, worker, encoder, denoiser, current, history, layer, base, stopped, request>>
Loading == {"encoder", "denoiser", "infer"}
RequestIds == {1, 2}

Init == /\ form = "closed" /\ worker = "idle"
        /\ encoder = FALSE /\ denoiser = FALSE /\ current = FALSE
        /\ history = "none" /\ layer = FALSE /\ base = "original" /\ stopped = FALSE /\ request = 0

Open == /\ form = "closed" /\ ~stopped /\ form' = "input" /\ current' = TRUE
        /\ UNCHANGED <<worker, encoder, denoiser, history, layer, base, stopped, request>>

Start == /\ form = "input" /\ current /\ worker = "idle"
         /\ form' = "waiting"
         /\ worker' = IF ~encoder THEN "encoder" ELSE IF ~denoiser THEN "denoiser" ELSE "infer"
         /\ request' \in RequestIds \ {request}
         /\ UNCHANGED <<encoder, denoiser, current, history, layer, base, stopped>>

LoadEncoder == /\ worker = "encoder" /\ worker' = "denoiser" /\ encoder' = TRUE
               /\ UNCHANGED <<form, denoiser, current, history, layer, base, stopped, request>>
LoadDenoiser == /\ worker = "denoiser" /\ worker' = "infer" /\ denoiser' = TRUE
                /\ UNCHANGED <<form, encoder, current, history, layer, base, stopped, request>>
Infer == /\ worker = "infer" /\ worker' = "result"
         /\ UNCHANGED <<form, encoder, denoiser, current, history, layer, base, stopped, request>>

Fail == /\ worker \in Loading /\ worker' = "idle" /\ form' = "input"
        /\ UNCHANGED <<encoder, denoiser, current, history, layer, base, stopped, request>>

Receive == /\ form = "waiting" /\ current /\ worker = "result"
           /\ worker' = "idle" /\ form' = "retarget"
           /\ UNCHANGED <<encoder, denoiser, current, history, layer, base, stopped, request>>
Retarget(outcome) == /\ form = "retarget" /\ current /\ form' = outcome
                     /\ UNCHANGED <<worker, encoder, denoiser, current, history, layer, base, stopped, request>>
EditInput == /\ form = "ready" /\ form' = "input"
             /\ UNCHANGED <<worker, encoder, denoiser, current, history, layer, base, stopped, request>>

Close == /\ form # "closed" /\ form' = "closed" /\ current' = FALSE
         /\ worker' = IF worker \in Loading THEN "cancelled" ELSE IF worker = "cancelled" THEN worker ELSE "idle"
         /\ UNCHANGED <<encoder, denoiser, history, layer, base, stopped, request>>
Cancel(id) == IF id = request THEN Close ELSE UNCHANGED vars
Retire == /\ worker = "cancelled" /\ worker' = "idle"
          /\ UNCHANGED <<form, encoder, denoiser, current, history, layer, base, stopped, request>>

Apply == /\ form = "ready" /\ current /\ history = "none"
         /\ form' = "closed" /\ current' = FALSE /\ history' = "done" /\ layer' = TRUE
         /\ UNCHANGED <<worker, encoder, denoiser, base, stopped, request>>
Undo == /\ form = "closed" /\ layer /\ history' = "undone" /\ layer' = FALSE
        /\ UNCHANGED <<worker, encoder, denoiser, form, current, base, stopped, request>>
Redo == /\ form = "closed" /\ history = "undone" /\ history' = "done" /\ layer' = TRUE
        /\ UNCHANGED <<worker, encoder, denoiser, form, current, base, stopped, request>>

Shutdown == /\ ~stopped /\ stopped' = TRUE /\ form' = "closed" /\ current' = FALSE
            /\ worker' = IF worker \in Loading \cup {"cancelled"} THEN "cancelled" ELSE "idle"
            /\ UNCHANGED <<encoder, denoiser, history, layer, base, request>>
Dispose == /\ stopped /\ worker = "idle" /\ (encoder \/ denoiser)
           /\ encoder' = FALSE /\ denoiser' = FALSE
           /\ UNCHANGED <<form, worker, current, history, layer, base, stopped, request>>

Next == Open \/ Start \/ LoadEncoder \/ LoadDenoiser \/ Infer \/ Fail \/ Receive
        \/ Retarget("ready") \/ Retarget("input") \/ EditInput \/ Close \/ Retire
        \/ (\E id \in RequestIds : Cancel(id))
        \/ Apply \/ Undo \/ Redo \/ Shutdown \/ Dispose
        \/ (form \in {"closed", "input", "ready"} /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars /\ WF_vars(Retire) /\ WF_vars(Dispose)

NoEditsBeforeApply == base = "original" /\ (layer = (history = "done"))
Exclusive == /\ (worker \in Loading \cup {"result"} => form = "waiting" /\ current)
             /\ (form \in {"retarget", "ready"} => worker = "idle" /\ current)
             /\ (form = "closed" => ~current)
ModelOrder == /\ (denoiser => encoder)
              /\ (worker = "infer" => encoder /\ denoiser)
StaleCancelDoesNotInterrupt == \A id \in RequestIds : (id # request /\ Cancel(id)) => worker' = worker
IgnoreStaleCancel == [][StaleCancelDoesNotInterrupt]_vars
ShutdownDrains == stopped ~> (worker = "idle" /\ ~encoder /\ ~denoiser)
=============================================================================
