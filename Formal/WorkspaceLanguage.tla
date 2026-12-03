------------------------- MODULE WorkspaceLanguage -------------------------
EXTENDS Integers, TLC

Languages == 1..10
English == 5
Unset == 0
Unknown == -1
Inputs == Languages \cup {Unset, Unknown}
Resolve(requested, windows) ==
    IF requested \in Languages THEN requested
    ELSE IF windows \in Languages THEN windows ELSE English

VARIABLES requested, windows, startup, active
vars == <<requested, windows, startup, active>>

Init ==
    /\ requested \in Inputs /\ windows \in Inputs
    /\ startup = <<requested, windows>>
    /\ active = Resolve(requested, windows)

SetOverride(code) == /\ requested' = code
                     /\ UNCHANGED <<windows, startup, active>>
SetWindows(code) == /\ windows' = code
                    /\ UNCHANGED <<requested, startup, active>>
Restart == /\ startup' = <<requested, windows>>
           /\ active' = Resolve(requested, windows)
           /\ UNCHANGED <<requested, windows>>

Next == Restart \/ (\E code \in Inputs : SetOverride(code) \/ SetWindows(code))
Spec == Init /\ [][Next]_vars
Consistent == active \in Languages /\ active = Resolve(startup[1], startup[2])
Replay == IF startup = <<requested, windows>>
          THEN PrintT(<<"workspaceLanguage", requested, windows, active>>)
          ELSE TRUE
=============================================================================
