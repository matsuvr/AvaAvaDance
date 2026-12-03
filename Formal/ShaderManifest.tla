--------------------------- MODULE ShaderManifest ---------------------------
EXTENDS Naturals, TLC
VARIABLES envelope, size, identity
vars == <<envelope,size,identity>>
Init == /\ envelope \in 0..5 /\ size \in {0,1,2,64,65} /\ identity \in 0..18
Next == UNCHANGED vars
Spec == Init /\ [][Next]_vars
Unique == size < 2 \/ identity \notin {1,2,3}
Accepted == envelope = 0 /\ size \in 1..64 /\ Unique /\ identity < 6
Replay == PrintT(<<"shaderManifest",envelope,size,identity,IF Accepted THEN 1 ELSE 0>>)
=========================================================================
