----------------------- MODULE DesktopInputQueue -----------------------
EXTENDS Naturals, Sequences
CONSTANT MaxSent
VARIABLES sent, pending, raw
vars == <<sent, pending, raw>>
Events == {"move", "resize", "press", "commit", "release"}
Merges(a, b) == a[1] = b[1] /\ a[1] \in {"move", "resize"}
Init == sent = 0 /\ pending = <<>> /\ raw = <<>>

Send(e) ==
    LET item == <<e, sent + 1>>
        replace == IF Len(pending) = 0 THEN FALSE ELSE Merges(pending[Len(pending)], item)
    IN /\ sent < MaxSent /\ sent' = sent + 1
       /\ pending' = Append(IF replace THEN SubSeq(pending, 1, Len(pending)-1) ELSE pending, item)
       /\ raw' = Append(raw, item)

RunEnd(s) == IF Head(s)[1] \in {"move", "resize"}
             THEN CHOOSE i \in 1..Len(s) :
                 (/\ \A j \in 1..i : s[j][1] = Head(s)[1]
                  /\ IF i = Len(s) THEN TRUE ELSE s[i+1][1] # Head(s)[1])
             ELSE 1
Poll == /\ Len(pending) > 0
        /\ pending' = Tail(pending)
        /\ raw' = SubSeq(raw, RunEnd(raw)+1, Len(raw))
        /\ UNCHANGED sent
Next == (\E e \in Events : Send(e)) \/ Poll \/ (sent = MaxSent /\ pending = <<>> /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Delivery == /\ (pending = <<>>) = (raw = <<>>)
            /\ IF raw = <<>> THEN TRUE ELSE Head(pending) = raw[RunEnd(raw)]
=========================================================================
