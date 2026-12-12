---------------------------- MODULE ModelImport ----------------------------
EXTENDS Naturals, Sequences
VARIABLES phase, before, order, selected, candidate, source, completeRig
vars == <<phase,before,order,selected,candidate,source,completeRig>>
Eligible == source # "avatar" \/ completeRig
Init == /\ phase = "read" /\ order \in {<<>>,<<1>>,<<1,2>>}
        /\ selected \in IF order = <<>> THEN {0} ELSE {order[i] : i \in DOMAIN order}
        /\ source \in {"avatar","restore","effect"} /\ completeRig \in BOOLEAN
        /\ before = [order |-> order, selected |-> selected] /\ candidate = "none"
PrepareShaders == /\ phase = "read" /\ phase' = "shaders" /\ UNCHANGED <<before,order,selected,candidate,source,completeRig>>
Decode == /\ phase = "shaders" /\ phase' = "validate" /\ candidate' = "private"
          /\ UNCHANGED <<before,order,selected,source,completeRig>>
Attach == /\ phase = "validate" /\ Eligible /\ Len(order) < 2 /\ phase' = "binding"
          /\ order' = Append(order,3) /\ selected' = 3 /\ candidate' = "attached" /\ UNCHANGED <<before,source,completeRig>>
Finish == /\ phase = "binding" /\ phase' = "done" /\ UNCHANGED <<before,order,selected,candidate,source,completeRig>>
Reject == /\ phase \in {"read","shaders","validate","binding"} /\ phase' = "failed"
          /\ order' = IF phase = "binding" THEN SubSeq(order,1,Len(order)-1) ELSE order
          /\ selected' = IF phase = "binding" THEN before.selected ELSE selected
          /\ candidate' = "none" /\ UNCHANGED <<before,source,completeRig>>
Next == PrepareShaders \/ Decode \/ Attach \/ Finish \/ Reject \/ (phase \in {"done","failed"} /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Preserved == phase \in {"read","shaders","validate","failed"} => order = before.order /\ selected = before.selected
Committed == phase = "done" => Eligible /\ order = Append(before.order,3) /\ selected = 3 /\ candidate = "attached"
Released == phase = "failed" => candidate = "none"
Capacity == Len(order) <= 2
=========================================================================
