---- MODULE CompositionRetiming ----
EXTENDS Integers

Frames == 0..2
Slots == {"motion", "composition"} \X Frames
Origin == <<"motion", 0>>
VARIABLES original, selected, delta, current, phase, operation, layer
VARIABLES draft, passiveDraft
vars == <<original, selected, delta, current, phase, operation, layer, draft, passiveDraft>>
At == <<"motion", 1>>
Local == operation \in {"overwrite", "fit", "layer"}
Dest(s) == <<s[1], s[2] + delta>>
Targets == {Dest(s) : s \in selected}
Movable == IF operation = "fit" THEN original[At] = 0 /\ original[<<"motion", 2>>] # 0
           ELSE Targets \subseteq Slots /\ Origin \notin (selected \cup Targets)
Init == /\ \E keys \in SUBSET Slots :
               /\ Origin \in keys
               /\ original = [s \in Slots |-> IF s \in keys THEN s[2] + 1 ELSE 0]
               /\ \/ /\ operation = "drag" /\ selected \in SUBSET keys /\ selected # {} /\ delta \in {-1, 1}
                  \/ /\ operation \in {"insert", "modelOnly"} /\ delta = 1
                     /\ selected = {s \in keys : s[2] >= 1 /\ (operation = "insert" \/ s[1] = "motion")}
                  \/ /\ operation \in {"overwrite", "fit", "layer"} /\ selected = {} /\ delta = 0
        /\ current = original /\ phase = "drag" /\ layer = {}
        /\ draft = "unregistered" /\ passiveDraft = "other avatar"
Moved == [s \in Slots |-> IF s \in Targets THEN original[<<s[1], s[2] - delta>>]
                          ELSE IF s \in selected THEN 0 ELSE original[s]]
Applied == IF operation \in {"insert", "overwrite", "fit"} THEN [Moved EXCEPT ![At] = 4] ELSE Moved
PlacedLayer == IF operation = "layer" THEN {f \in Frames : At[2] <= f /\ f <= At[2]} ELSE {}
PlacedDraft == IF Local \/ operation = "insert" THEN "sample" ELSE "unregistered"
Drop == /\ phase = "drag"
        /\ phase' = IF Movable THEN "applied" ELSE "rejected"
        /\ current' = IF Movable THEN Applied ELSE current
        /\ layer' = PlacedLayer
        /\ draft' = IF Movable THEN PlacedDraft ELSE draft
Undo == /\ phase = "applied" /\ phase' = "undone" /\ current' = original /\ layer' = {}
        /\ draft' = "unregistered"
Redo == /\ phase = "undone" /\ phase' = "applied" /\ current' = Applied /\ layer' = PlacedLayer
        /\ draft' = PlacedDraft
Next == /\ UNCHANGED <<original, selected, delta, operation, passiveDraft>>
        /\ (Drop \/ Undo \/ Redo \/ (phase = "rejected" /\ UNCHANGED <<current, phase, layer, draft>>))
Spec == Init /\ [][Next]_vars
AnchorPreserved == current[Origin] = original[Origin]
AtomicRejectOrUndo == phase # "applied" => current = original
MovedTogether == phase = "applied" =>
    /\ \A s \in selected : current[Dest(s)] = original[s]
    /\ \A s \in selected \ Targets : (operation # "insert" \/ s # At) => current[s] = 0
    /\ \A s \in Slots \ (selected \cup Targets) :
        (s # At \/ operation \in {"drag", "modelOnly", "layer"}) => current[s] = original[s]
PlacementScope ==
    /\ passiveDraft = "other avatar"
    /\ (phase # "applied" => draft = "unregistered")
    /\ (phase = "applied" /\ (Local \/ operation = "insert") => draft = "sample")
    /\ layer = (IF phase = "applied" /\ operation = "layer" THEN {1} ELSE {})
    /\ (operation = "layer" => current = original)
    /\ (phase = "applied" /\ operation \in {"insert", "overwrite", "fit"} => current[At] = 4)
    /\ (phase = "applied" /\ operation = "fit" => original[At] = 0 /\ current[<<"motion", 2>>] # 0)
    /\ (Local \/ operation = "modelOnly" => \A f \in Frames :
          current[<<"composition", f>>] = original[<<"composition", f>>])
    /\ (phase = "applied" /\ operation = "insert" =>
          current[<<"composition", 2>>] = original[<<"composition", 1>>] /\ current[<<"composition", 1>>] = 0)
Interpolate(a,b,i,n) == (a*(n-i)+b*i) \div n
SplitSample(a,b,cut,delay,f) ==
    LET split == IF cut = 4 THEN 3 ELSE cut
        held == Interpolate(a,b,split,4)
    IN IF f <= split THEN Interpolate(a,held,f,split)
       ELSE IF f <= split + delay THEN held
       ELSE Interpolate(held,b,f-split-delay,4-split)
PreserveSamples ==
    \A a,b \in {0,4,8}, cut \in 1..4, delay \in 1..2, f \in 0..4 :
        SplitSample(a,b,cut,delay,IF f < cut THEN f ELSE f + delay) = Interpolate(a,b,f,4)
ASSUME PreserveSamples
====
