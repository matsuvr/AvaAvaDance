--------------------------- MODULE MotionSuggestion ---------------------------
EXTENDS Integers
VARIABLES form, worker, encoder, denoiser, current, history, base, stopped, request, gpuRequested
VARIABLES span, cursor, placement, cancel
gap == span > 0
width == IF span > 240 THEN 240 ELSE span
first == LET centered == cursor - width \div 2
         IN IF centered < 1 THEN 1 ELSE IF centered + width > span THEN span - width + 1 ELSE centered
state == <<form, worker, encoder, denoiser, current, history, base, stopped, request, gpuRequested, span, cursor, placement>>
vars == <<state, cancel>>
Placements == {"insert", "overwrite", "layer"} \cup (IF gap THEN {"fit"} ELSE {})
Loading == {"encoder", "denoiser", "infer"}
RequestIds == {1, 2, 3}

Init == /\ form = "closed" /\ worker = "idle"
        /\ encoder = FALSE /\ denoiser = "none" /\ gpuRequested = TRUE /\ current = FALSE
        /\ history = "none" /\ base = "original" /\ stopped = FALSE /\ request = 0
        /\ span \in {0,1,11,240,241,411} /\ placement = "insert" /\ cancel = 0
        /\ cursor \in IF span > 240 THEN {1, span \div 2, span} ELSE {span}

Open == /\ form = "closed" /\ ~stopped /\ form' = "input" /\ current' = TRUE
        /\ placement' = IF gap THEN "fit" ELSE "insert"
        /\ UNCHANGED <<worker, encoder, denoiser, history, base, stopped, request>>
ChangePlacement == /\ form \in {"input", "preview"} /\ placement' \in Placements /\ placement' # placement
                   /\ form' = "input"
                   /\ UNCHANGED <<current, worker, encoder, denoiser, history, base, stopped, request>>

Start == /\ form \in {"input", "preview"} /\ current /\ worker = "idle"
         /\ form' = "waiting"
         /\ gpuRequested' \in BOOLEAN
         /\ worker' = IF ~encoder THEN "encoder"
                       ELSE IF gpuRequested' # gpuRequested \/ denoiser = "none" THEN "denoiser" ELSE "infer"
         /\ request' = CHOOSE id \in RequestIds : id \notin {request, cancel}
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
QueueCancel == /\ worker \in Loading /\ cancel = 0 /\ cancel' = request /\ UNCHANGED state
DeliverCancel == /\ cancel # 0 /\ cancel' = 0
                 /\ IF cancel = request /\ worker \in Loading
                    THEN Close /\ UNCHANGED <<gpuRequested, span, cursor, placement>>
                    ELSE UNCHANGED state
Invalidate == /\ current /\ current' = FALSE
              /\ UNCHANGED <<form, worker, encoder, denoiser, history, base, stopped, request>>
Retire == /\ worker = "cancelled" /\ worker' = "idle"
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
Dispose == /\ stopped /\ worker = "idle" /\ (encoder \/ denoiser # "none")
           /\ encoder' = FALSE /\ denoiser' = "none"
           /\ UNCHANGED <<form, worker, current, history, base, stopped, request>>

Fallback == /\ worker = "infer" /\ denoiser = "gpu"
            /\ denoiser' = "cpu"
            /\ UNCHANGED <<worker, form, encoder, current, history, base, stopped, request>>

Advance == Fallback \/ LoadEncoder \/ LoadDenoiser \/ Infer \/ Fail \/ Receive
        \/ Retarget("preview") \/ Retarget("input") \/ EditInput \/ Close \/ Retire
        \/ Invalidate
        \/ Apply \/ Undo \/ Redo \/ Shutdown \/ Dispose
        \/ (form \in {"closed", "input", "preview"} /\ UNCHANGED vars)
Next == \/ QueueCancel \/ DeliverCancel
        \/ /\ UNCHANGED <<span, cursor, cancel>>
           /\ \/ Start /\ UNCHANGED placement
              \/ UNCHANGED gpuRequested /\ (Open \/ ChangePlacement \/ (Advance /\ UNCHANGED placement))
Spec == Init /\ [][Next]_vars /\ WF_vars((Retire \/ Dispose) /\ UNCHANGED <<gpuRequested, span, cursor, placement, cancel>>)

NoEditsBeforeApply == base = IF history = "done" THEN "generated" ELSE "original"
PlacementSafety == /\ placement \in Placements
                   /\ (Open => placement' = (IF span > 0 THEN "fit" ELSE "insert"))
                   /\ (placement = "fit" => width \in 1..240 /\ first >= 1 /\ first + width - 1 <= span /\
                       cursor \in first..(first + width - 1) /\
                       (first > 1 /\ first + width - 1 < span => cursor = first + width \div 2))
                   /\ (history = "none" /\ history' = "done" => current /\ form = "preview")
                   /\ (ChangePlacement => form' = "input" /\ UNCHANGED <<base, history>>)
                   /\ (Apply => UNCHANGED placement)
PlacementContract == [][PlacementSafety]_vars
Exclusive == /\ (worker \in Loading \cup {"result"} => form = "waiting")
             /\ (form \in {"retarget", "preview"} => worker = "idle")
             /\ (form = "closed" => ~current)
ModelOrder == /\ (denoiser # "none" => encoder)
              /\ (worker = "infer" => encoder /\ denoiser # "none" /\ (denoiser = "gpu" => gpuRequested))
StaleCancelDoesNotInterrupt == cancel # 0 /\ cancel # request /\ cancel' = 0 => UNCHANGED state
IgnoreStaleCancel == [][StaleCancelDoesNotInterrupt]_vars
ShutdownDrains == stopped ~> (worker = "idle" /\ ~encoder /\ denoiser = "none")
=============================================================================
