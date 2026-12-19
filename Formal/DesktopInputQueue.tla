----------------------- MODULE DesktopInputQueue -----------------------
EXTENDS Naturals, Sequences
CONSTANT MaxSent
VARIABLES sent, pending, raw, retained
vars == <<sent, pending, raw, retained>>
Events == {"hoverA", "hoverB", "resize", "press", "drag", "commit", "release"}
MergeKey(e) == CASE e = "hoverA" -> 1 [] e = "hoverB" -> 2 [] e = "resize" -> 3 [] OTHER -> 0
Merges(a, b) == MergeKey(b[1]) # 0 /\ MergeKey(a[1]) = MergeKey(b[1])
Init == sent = 0 /\ pending = <<>> /\ raw = <<>> /\ retained = 0

Send(e) ==
    LET item == <<e, sent + 1>>
        replace == IF Len(pending) = 0 THEN FALSE ELSE Merges(pending[Len(pending)], item)
    IN /\ sent < MaxSent /\ sent' = sent + 1
       /\ pending' = Append(IF replace THEN SubSeq(pending, 1, Len(pending)-1) ELSE pending, item)
       /\ raw' = Append(raw, item)
       /\ retained' = 0

RunEnd(s) == IF Head(s)[1] \in {"hoverA", "hoverB", "resize"}
             THEN CHOOSE i \in 1..Len(s) :
                 (/\ \A j \in 1..i : s[j][1] = Head(s)[1]
                  /\ IF i = Len(s) THEN TRUE ELSE s[i+1][1] # Head(s)[1])
             ELSE 1
ShortRead == /\ Len(pending) > 0 /\ retained' = Head(pending)[2]
             /\ UNCHANGED <<sent, pending, raw>>
Poll == /\ Len(pending) > 0 /\ retained' = 0
        /\ pending' = Tail(pending)
        /\ raw' = SubSeq(raw, RunEnd(raw)+1, Len(raw))
        /\ UNCHANGED sent
Next == (\E e \in Events : Send(e)) \/ Poll \/ ShortRead \/ (sent = MaxSent /\ pending = <<>> /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
Delivery == /\ (pending = <<>>) = (raw = <<>>)
            /\ (retained # 0 => pending # <<>> /\ Head(pending)[2] = retained)
            /\ IF raw = <<>> THEN TRUE ELSE Head(pending) = raw[RunEnd(raw)]
ReadAvailable == pending # <<>> =>
    /\ ENABLED (ShortRead /\ retained' = Head(pending)[2] /\ UNCHANGED <<pending, raw>>)
    /\ ENABLED (Poll /\ pending' = Tail(pending))
=========================================================================
