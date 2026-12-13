------------------------- MODULE PackageAssembly -------------------------
EXTENDS Naturals, Sequences, TLC
VARIABLES order, samePath
vars == <<order, samePath>>
Parts == 1..6
AppleDouble == 7
BadAppleDouble == 8
BadBinaryPrefab == 9
Special == {AppleDouble, BadAppleDouble, BadBinaryPrefab}
Seen == {order[i] : i \in 1..Len(order)}
PartsOf(g) == {p \in 1..3 : p + 3 * (g-1) \in Seen}
Owners == {g \in 1..2 : PartsOf(g) # {}}
Complete(g) == 1 \in PartsOf(g) /\ PartsOf(g) \cap {2,3} # {}
CanPublish == /\ (\A g \in Owners : Complete(g)) /\ ~(samePath /\ Owners = {1,2})
              /\ Seen \cap {BadAppleDouble, BadBinaryPrefab} = {}
Bit(b) == IF b THEN 1 ELSE 0
Flags(g) == IF ~CanPublish \/ g \notin Owners THEN 0
            ELSE 1 + 2 * Bit(2 \in PartsOf(g)) + 4 * Bit(3 \in PartsOf(g))
Init == order = <<>> /\ samePath \in BOOLEAN
Next == \/ /\ Seen \cap Special = {}
           /\ \E part \in Parts \ Seen : order' = Append(order, part) /\ UNCHANGED samePath
        \/ /\ Seen \in {{}, {1,2}, {1,2,3}}
           /\ \E part \in Special : order' = Append(order, part) /\ UNCHANGED samePath
        \/ (Seen = Parts \/ Seen \cap Special # {}) /\ UNCHANGED vars
Spec == Init /\ [][Next]_vars
Replay == PrintT(<<"package", Bit(samePath), Bit(CanPublish), Flags(1), Flags(2)>> \o order)
=========================================================================
