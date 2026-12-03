---------------------------- MODULE ProjectArchive ----------------------------
EXTENDS Naturals, TLC
VARIABLES motion, model, shader, fault, limit
vars == <<motion,model,shader,fault,limit>>
Init == /\ motion \in {0,1,4,5} /\ model \in {0,2,4} /\ shader \in {0,3,5}
        /\ fault \in 0..8 /\ limit \in {0,4,5}
Next == UNCHANGED vars
Spec == Init /\ [][Next]_vars
Accepted == fault = 0 /\ shader <= limit
Replay == PrintT(<<"archive",motion,model,shader,fault,limit,IF Accepted THEN 1 ELSE 0>>)
=========================================================================
