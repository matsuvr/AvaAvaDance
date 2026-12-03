---------------------------- MODULE ShaderRestore ----------------------------
EXTENDS Naturals, TLC
VARIABLES receipt, metadata, corrupt
vars == <<receipt,metadata,corrupt>>
Init == /\ receipt \in 0..7 /\ metadata \in 0..6 /\ corrupt \in SUBSET {0,1,2}
Next == UNCHANGED vars
Spec == Init /\ [][Next]_vars
Bit(b) == IF b THEN 1 ELSE 0
Accepted == receipt = 0 /\ metadata = 0 /\ corrupt = {}
Replay == PrintT(<<"shaderRestore", receipt, metadata, Bit(0 \in corrupt),
                   Bit(1 \in corrupt), Bit(2 \in corrupt), Bit(Accepted)>>)
=========================================================================
