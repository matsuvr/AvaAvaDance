------------------------- MODULE DesktopDelivery -------------------------
EXTENDS Integers, TLC
VARIABLES live, doc, layout, input, frame, staleInput, staleFrame, bad
vars == <<live, doc, layout, input, frame, staleInput, staleFrame, bad>>
Init == /\ live = TRUE /\ doc = 0 /\ layout = 0
        /\ input = -1 /\ frame = <<-1,-1>>
        /\ staleInput = FALSE /\ staleFrame = FALSE /\ bad = FALSE
Queue == /\ live /\ input = -1 /\ input' = doc /\ staleInput' = FALSE
         /\ UNCHANGED <<live, doc, layout, frame, staleFrame, bad>>
Readback == /\ live /\ frame[1] = -1 /\ frame' = <<doc, layout>> /\ staleFrame' = FALSE
            /\ UNCHANGED <<live, doc, layout, input, staleInput, bad>>
Replace == /\ live /\ doc < 2 /\ doc' = doc + 1
           /\ staleInput' = (input # -1) /\ staleFrame' = (frame[1] # -1)
           /\ UNCHANGED <<live, layout, input, frame, bad>>
Resize == /\ live /\ layout < 2 /\ layout' = layout + 1
          /\ staleFrame' = (frame[1] # -1)
          /\ UNCHANGED <<live, doc, input, frame, staleInput, bad>>
Close == /\ live /\ live' = FALSE
         /\ staleInput' = (input # -1) /\ staleFrame' = (frame[1] # -1)
         /\ UNCHANGED <<doc, layout, input, frame, bad>>
InputOK == live /\ input = doc
FrameOK == live /\ frame = <<doc,layout>>
Dispatch == /\ input # -1 /\ input' = -1 /\ staleInput' = FALSE
            /\ bad' = (bad \/ (InputOK /\ staleInput))
            /\ UNCHANGED <<live, doc, layout, frame, staleFrame>>
Present == /\ frame[1] # -1 /\ frame' = <<-1,-1>> /\ staleFrame' = FALSE
           /\ bad' = (bad \/ (FrameOK /\ staleFrame))
           /\ UNCHANGED <<live, doc, layout, input, staleInput>>
Next == Queue \/ Readback \/ Replace \/ Resize \/ Close \/ Dispatch \/ Present
        \/ (~live /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Safe == ~bad
Current == /\ (input # -1 => InputOK = ~staleInput)
           /\ (frame[1] # -1 => FrameOK = ~staleFrame)
Replay == IF input # -1 /\ frame[1] # -1 THEN
    PrintT(<<"desktop",IF live THEN 1 ELSE 0,doc,layout,input,frame[1],frame[2],
             IF InputOK THEN 1 ELSE 0,IF FrameOK THEN 1 ELSE 0>>) ELSE TRUE
=========================================================================
