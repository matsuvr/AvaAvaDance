------------------------- MODULE DesktopCapture -------------------------
EXTENDS Integers, TLC
VARIABLES live, doc, layout, window, request, phase, stale, bad
vars == <<live, doc, layout, window, request, phase, stale, bad>>
Init == /\ live = TRUE /\ doc = 0 /\ layout = 0 /\ window = 1
        /\ request = <<0,0,0>> /\ phase = "idle" /\ stale = FALSE /\ bad = FALSE
Begin == /\ live /\ phase = "idle" /\ phase' = "queued"
         /\ request' \in {<<doc,layout,0>>, <<doc,layout,window>>}
         /\ UNCHANGED <<live,doc,layout,window,stale,bad>>
Draw == /\ phase = "queued" /\ phase' = "drawn"
        /\ UNCHANGED <<live,doc,layout,window,request,stale,bad>>
Matches == live /\ request[1] = doc /\ request[2] = layout /\ request[3] \in {0,window}
Replace == /\ live /\ doc = 0 /\ doc' = 1 /\ stale' = (phase # "idle")
           /\ UNCHANGED <<live,layout,window,request,phase,bad>>
Resize == /\ live /\ layout = 0 /\ layout' = 1 /\ stale' = (phase # "idle")
          /\ UNCHANGED <<live,doc,window,request,phase,bad>>
Reopen == /\ live /\ window = 1 /\ window' = 2
          /\ stale' = (stale \/ (phase # "idle" /\ request[3] # 0))
          /\ UNCHANGED <<live,doc,layout,request,phase,bad>>
Close == /\ live /\ live' = FALSE /\ stale' = (phase # "idle")
         /\ UNCHANGED <<doc,layout,window,request,phase,bad>>
Finish == /\ phase # "idle" /\ phase' = "idle" /\ stale' = FALSE
          /\ bad' = (bad \/ (phase = "drawn" /\ Matches /\ stale))
          /\ UNCHANGED <<live,doc,layout,window,request>>
Next == Begin \/ Draw \/ Replace \/ Resize \/ Reopen \/ Close \/ Finish \/ UNCHANGED vars
Spec == Init /\ [][Next]_vars /\ WF_vars(Finish)
Safe == ~bad /\ (phase # "idle" => Matches = ~stale)
Released == (phase # "idle") ~> (phase = "idle")
Replay == IF phase # "idle" THEN PrintT(<<"desktopCapture", IF live THEN 1 ELSE 0, doc,layout,window,
                                          request[1],request[2],request[3], IF Matches THEN 1 ELSE 0>>)
          ELSE TRUE
=========================================================================
