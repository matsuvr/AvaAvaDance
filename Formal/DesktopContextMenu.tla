------------------------ MODULE DesktopContextMenu ------------------------
EXTENDS Naturals, TLC
VARIABLES last, active, queued, used, obsolete, bad, liveMap, shownMap, pressedMap
commands == <<last, active, queued, used, obsolete, bad>>
maps == <<liveMap, shownMap, pressedMap>>
vars == <<last, active, queued, used, obsolete, bad, liveMap, shownMap, pressedMap>>
Init == /\ last = 0 /\ active = 0 /\ queued = 0 /\ used = {}
        /\ obsolete = FALSE /\ bad = FALSE
        /\ liveMap = 1 /\ shownMap = 1 /\ pressedMap = 0
Scroll == /\ liveMap < 3 /\ liveMap' = liveMap + 1
          /\ UNCHANGED <<shownMap, pressedMap, commands>>
Publish == /\ shownMap < liveMap /\ shownMap' = liveMap
           /\ UNCHANGED <<liveMap, pressedMap, commands>>
Press == /\ pressedMap = 0 /\ pressedMap' = shownMap
         /\ UNCHANGED <<liveMap, shownMap, commands>>
CanPick == pressedMap = shownMap /\ shownMap = liveMap
Open == /\ last < 3 /\ pressedMap # 0
        /\ last' = last+1 /\ pressedMap' = 0
        /\ active' = IF CanPick THEN last+1 ELSE active
        /\ obsolete' = IF CanPick THEN queued # 0 ELSE obsolete
        /\ bad' = bad \/ (active' = last+1 /\ (pressedMap # shownMap \/ pressedMap # liveMap))
        /\ UNCHANGED <<queued, used, liveMap, shownMap>>
Invalidate == /\ active # 0 /\ active' = 0 /\ obsolete' = (queued # 0)
              /\ UNCHANGED <<last, queued, used, bad, maps>>
Queue == /\ active # 0 /\ queued = 0 /\ queued' = active /\ obsolete' = FALSE
         /\ UNCHANGED <<last, active, used, bad, maps>>
Matches == active # 0 /\ active = queued
Deliver(run) == /\ queued # 0 /\ queued' = 0 /\ obsolete' = FALSE
                /\ active' = IF Matches THEN 0 ELSE active
                /\ used' = IF run /\ Matches THEN used \cup {queued} ELSE used
                /\ bad' = bad \/ (Matches /\ (obsolete \/ queued \in used))
                /\ UNCHANGED <<last, maps>>
ReplayOld == /\ queued = 0 /\ \E id \in used: queued' = id
             /\ obsolete' = TRUE /\ UNCHANGED <<last, active, used, bad, maps>>
Next == Scroll \/ Publish \/ Press \/ Open \/ Invalidate \/ Queue \/ Deliver(TRUE) \/ Deliver(FALSE) \/ ReplayOld \/ UNCHANGED vars
Spec == Init /\ [][Next]_vars
Fresh == /\ ~bad /\ (queued # 0 => Matches = ~obsolete)
Replay == PrintT(<<"desktopMenu", queued, active, IF Matches THEN 1 ELSE 0>>)
==========================================================================
