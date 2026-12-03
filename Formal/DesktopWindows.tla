-------------------------- MODULE DesktopWindows --------------------------
EXTENDS Naturals, TLC
VARIABLES last, current, revision, queued, captured, obsolete, staleWrite
vars == <<last, current, revision, queued, captured, obsolete, staleWrite>>
Init == /\ last = 0 /\ current = 0 /\ revision = 0 /\ queued = 0
        /\ captured = 0 /\ obsolete = FALSE /\ staleWrite = FALSE
Open == /\ current = 0 /\ last < 3 /\ last' = last+1 /\ current' = last+1 /\ revision' = 0
        /\ UNCHANGED <<queued, captured, obsolete, staleWrite>>
Close == /\ current # 0 /\ current' = 0 /\ obsolete' = (queued # 0)
         /\ UNCHANGED <<last, revision, queued, captured, staleWrite>>
Select == /\ current # 0 /\ revision < 2 /\ revision' = revision+1 /\ obsolete' = (queued # 0)
          /\ UNCHANGED <<last, current, queued, captured, staleWrite>>
Enqueue == /\ current # 0 /\ queued = 0 /\ queued' = current /\ captured' = revision /\ obsolete' = FALSE
           /\ UNCHANGED <<last, current, revision, staleWrite>>
WindowMatches == current > 0 /\ queued = current
Matches == WindowMatches /\ captured = revision
Dispatch == /\ queued # 0 /\ queued' = 0 /\ obsolete' = FALSE
            /\ staleWrite' = (staleWrite \/ (Matches /\ obsolete))
            /\ UNCHANGED <<last, current, revision, captured>>
Next == Open \/ Close \/ Select \/ Enqueue \/ Dispatch \/ (last = 3 /\ current = 0 /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Fresh == /\ ~staleWrite /\ (queued # 0 => Matches = ~obsolete)
Replay == PrintT(<<"desktopWindow", queued, current, captured, revision,
                  IF WindowMatches THEN 1 ELSE 0, IF Matches THEN 1 ELSE 0>>)
==========================================================================
