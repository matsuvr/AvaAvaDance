------------------------------ MODULE MotionDraft ------------------------------
EXTENDS Naturals, Sequences
VARIABLES pending, draft, version, busy, undo, keys, source, receipt, writes, reply
vars == <<pending, draft, version, busy, undo, keys, source, receipt, writes, reply>>
Init == /\ pending = "none" /\ draft = "none" /\ version = 0 /\ busy = FALSE
        /\ undo = 0 /\ keys = <<0,0>> /\ source = 0 /\ receipt = FALSE
        /\ writes = 0 /\ reply = "none"
Context == /\ pending = "none" /\ draft = "none" /\ ~receipt
           /\ pending' = "captured" /\ source' = version
           /\ UNCHANGED <<draft, version, busy, undo, keys, receipt, writes, reply>>
Compile == /\ pending = "captured" /\ ~busy
           /\ pending' = "computing"
           /\ UNCHANGED <<draft, version, busy, undo, keys, source, receipt, writes, reply>>
Finish == /\ pending = "computing"
          /\ draft' = IF version = source /\ ~busy THEN "ready" ELSE "none"
          /\ pending' = "none"
          /\ UNCHANGED <<version, busy, undo, keys, source, receipt, writes, reply>>
ChangeInput == /\ version < 2 /\ version' = version+1
               /\ UNCHANGED <<pending, draft, busy, undo, keys, source, receipt, writes, reply>>
SetBusy == /\ busy' = ~busy
           /\ UNCHANGED <<pending, draft, version, undo, keys, source, receipt, writes, reply>>
Expire == /\ (pending = "captured" \/ draft = "ready")
          /\ pending' = "none" /\ draft' = "none"
          /\ UNCHANGED <<version, busy, undo, keys, source, receipt, writes, reply>>
Preview == /\ draft = "ready" /\ ~busy /\ version = source
           /\ reply' = "previewed"
           /\ UNCHANGED <<pending, draft, version, busy, undo, keys, source, receipt, writes>>
Apply == /\ (draft = "ready" \/ receipt)
         /\ IF receipt
               THEN /\ reply' = "replayed" /\ UNCHANGED <<draft, undo, keys, receipt, writes, version>>
               ELSE IF version = source /\ ~busy
                       THEN /\ receipt' = TRUE /\ reply' = "applied" /\ draft' = "none"
                            /\ keys' = <<1,1>> /\ undo' = undo+1 /\ writes' = writes+1
                            /\ version' = version+1
                       ELSE /\ reply' = "rejected" /\ UNCHANGED <<draft, undo, keys, receipt, writes, version>>
         /\ UNCHANGED <<pending, busy, source>>
Undo == /\ receipt /\ keys = <<1,1>>
        /\ keys' = <<0,0>> /\ undo' = 0
        /\ UNCHANGED <<pending, draft, version, busy, source, receipt, writes, reply>>
Redo == /\ receipt /\ keys = <<0,0>>
        /\ keys' = <<1,1>> /\ undo' = 1
        /\ UNCHANGED <<pending, draft, version, busy, source, receipt, writes, reply>>
Next == Context \/ Compile \/ Finish \/ ChangeInput \/ SetBusy \/ Expire \/ Preview \/ Apply \/ Undo \/ Redo
Spec == Init /\ [][Next]_vars
Atomic == /\ keys[1] = keys[2] /\ keys[1] = undo
          /\ writes \in {0,1} /\ (receipt <=> writes = 1)
OnlyCurrent == [][(writes' > writes => version = source /\ ~busy /\ draft = "ready")]_vars
ReadOnly == [][((Context \/ Compile \/ Finish \/ Expire \/ Preview) => UNCHANGED <<undo, keys, writes>>)]_vars
=============================================================================
