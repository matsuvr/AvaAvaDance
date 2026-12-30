-------------------------- MODULE McpDiscovery --------------------------
VARIABLES current, legacy, phase, selected
vars == <<current, legacy, phase, selected>>
Pids == {1, 2}
Sources == [Pids -> {"missing", "stale", "live"}]
Init == /\ current \in Sources /\ legacy \in Sources
        /\ phase = "start" /\ selected = [pid \in Pids |-> "none"]
Probe(source, name) ==
    selected' = [pid \in Pids |-> IF selected[pid] = "none" /\ source[pid] = "live"
                                  THEN name ELSE selected[pid]]
Next == /\ UNCHANGED <<current, legacy>>
        /\ \/ phase = "start" /\ Probe(current, "current") /\ phase' = "fallback"
           \/ phase = "fallback" /\ Probe(legacy, "legacy") /\ phase' = "done"
           \/ phase = "done" /\ UNCHANGED <<phase, selected>>
Spec == Init /\ [][Next]_vars
DiscoverySafe == \A pid \in Pids :
    /\ (selected[pid] = "current" => current[pid] = "live")
    /\ (selected[pid] = "legacy" => current[pid] # "live" /\ legacy[pid] = "live")
    /\ (phase = "done" => (selected[pid] # "none") = ("live" \in {current[pid], legacy[pid]}))
=========================================================================
