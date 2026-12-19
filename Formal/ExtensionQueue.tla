-------------------------- MODULE ExtensionQueue --------------------------
EXTENDS Naturals, MotionContract
VARIABLES pending, targets, active, activation, document, changed, busy, invalid,
          malformed, outcome, written
vars == <<pending, targets, active, activation, document, changed, busy, invalid,
          malformed, outcome, written>>
Tracks == {1,2}
Init == /\ pending = "none" /\ targets = {} /\ active = TRUE
        /\ activation = 0 /\ document = 0 /\ changed = {} /\ busy = "idle"
        /\ invalid = FALSE /\ malformed = FALSE /\ outcome = "waiting" /\ written = {}
Capture(client) ==
    /\ pending = "none" /\ (client = "plugin" => active)
    /\ pending' = client /\ targets' \in (SUBSET Tracks) \ {{}}
    /\ malformed' \in BOOLEAN /\ outcome' = "waiting" /\ written' = {}
    /\ invalid' = FALSE /\ activation' = 0 /\ document' = 0 /\ changed' = {}
    /\ UNCHANGED <<busy, active>>
Edit(t) == /\ pending # "none"
           /\ changed' = changed \cup {t} /\ invalid' = (invalid \/ t \in targets)
           /\ UNCHANGED <<pending, targets, active, activation, document, busy, malformed, outcome, written>>
ReplaceDocument == /\ pending # "none"
                   /\ document' = 1 /\ changed' = {} /\ invalid' = TRUE
                   /\ UNCHANGED <<pending, targets, active, activation, busy, malformed, outcome, written>>
TogglePlugin == /\ active' = ~active
                /\ activation' = IF active THEN 1 ELSE activation
                /\ invalid' = (invalid \/ (active /\ pending = "plugin"))
                /\ UNCHANGED <<pending, targets, document, changed, busy, malformed, outcome, written>>
SetBusy == /\ busy' \in {"idle","bake","export","import"}
           /\ UNCHANGED <<pending, targets, active, activation, document, changed, invalid, malformed, outcome, written>>
Dispatch ==
    /\ pending # "none" /\ ~(pending = "plugin" /\ busy = "bake")
    /\ LET allowed == IF pending = "plugin" THEN active /\ activation = 0 ELSE busy = "idle"
           accept == allowed /\ ValidBatch(document = 0, changed, targets, malformed)
       IN /\ outcome' = IF accept THEN "applied" ELSE "rejected"
          /\ written' = IF accept THEN targets ELSE {}
    /\ pending' = "none"
    /\ UNCHANGED <<targets, active, activation, document, changed, busy, invalid, malformed>>
Next == (\E c \in {"plugin","mcp"} : Capture(c)) \/ (\E t \in Tracks : Edit(t))
        \/ ReplaceDocument \/ TogglePlugin \/ SetBusy \/ Dispatch
Spec == Init /\ [][Next]_vars
NoStaleWrite == outcome = "applied" => ~invalid /\ ~malformed
WholeBatch == IF outcome = "applied" THEN written = targets /\ written # {} ELSE written = {}
Eligible == ~invalid /\ ~malformed /\ (IF pending = "mcp" THEN busy = "idle" ELSE active)
DispatchAvailable == (ENABLED Dispatch) <=>
    (pending = "mcp" \/ (pending = "plugin" /\ busy # "bake"))
EligibleDelivered == [][(pending # "none" /\ pending' = "none" =>
    /\ (pending = "plugin" => busy # "bake")
    /\ outcome' = (IF Eligible THEN "applied" ELSE "rejected")
    /\ written' = (IF Eligible THEN targets ELSE {}))]_vars
=========================================================================
