---- MODULE VmcCapture ----
EXTENDS Naturals, Sequences

VARIABLES phase, current, offset, buffered, committed, history, validCommit
vars == <<phase, current, offset, buffered, committed, history, validCommit>>
Frames == 0..3
InitialKeys == [f \in Frames |-> IF f = 2 THEN "old" ELSE "rest"]
Apply(take, start) == [f \in Frames |->
    IF f >= start /\ f < start + Len(take) THEN take[f - start + 1][1] ELSE InitialKeys[f]]
Keys == IF history = "applied" THEN Apply(committed, offset) ELSE InitialKeys

Init == /\ phase = "closed" /\ current = TRUE /\ offset = 0
        /\ buffered = <<>> /\ committed = <<>> /\ history = "none" /\ validCommit = TRUE
Open == /\ phase = "closed" /\ history = "none" /\ phase' = "setup" /\ current' = TRUE
        /\ UNCHANGED <<offset, buffered, committed, history, validCommit>>
Listen == /\ phase = "setup" /\ current /\ phase' = "recording"
          /\ UNCHANGED <<current, offset, buffered, committed, history, validCommit>>
LocalPeers == {"loopback", "lan"}
Receive(peer) == /\ phase = "recording" /\ Len(buffered) < 2 /\ peer \in LocalPeers
           /\ \E pose \in {"a", "b"} : buffered' = Append(buffered, <<pose,peer>>)
           /\ UNCHANGED <<phase, current, offset, committed, history, validCommit>>
Stop == /\ phase = "recording" /\ phase' = IF buffered = <<>> THEN "setup" ELSE "ready"
        /\ UNCHANGED <<current, offset, buffered, committed, history, validCommit>>
Fail == /\ phase = "recording" /\ phase' = "setup" /\ buffered' = <<>>
        /\ UNCHANGED <<current, offset, committed, history, validCommit>>
Move == /\ phase = "ready" /\ offset' \in Frames
        /\ UNCHANGED <<phase, current, buffered, committed, history, validCommit>>
Invalidate == /\ phase # "closed" /\ current /\ current' = FALSE
              /\ UNCHANGED <<phase, offset, buffered, committed, history, validCommit>>
Cancel == /\ phase # "closed" /\ phase' = "closed" /\ buffered' = <<>>
          /\ UNCHANGED <<current, offset, committed, history, validCommit>>
Insert == /\ phase = "ready" /\ current /\ offset + Len(buffered) <= 4
          /\ phase' = "closed" /\ history' = "applied" /\ committed' = buffered
          /\ validCommit' = current /\ buffered' = <<>> /\ UNCHANGED <<current, offset>>
Undo == /\ history = "applied" /\ history' = "undone"
        /\ UNCHANGED <<phase, current, offset, buffered, committed, validCommit>>
Redo == /\ history = "undone" /\ history' = "applied"
        /\ UNCHANGED <<phase, current, offset, buffered, committed, validCommit>>

Next == Open \/ Listen \/ (\E peer \in LocalPeers \cup {"external"} : Receive(peer)) \/ Stop \/ Fail \/ Move \/ Invalidate \/ Cancel \/ Insert \/ Undo \/ Redo
Spec == Init /\ [][Next]_vars
CompleteTake == /\ (phase \in {"setup", "closed"} => buffered = <<>>)
                /\ (phase = "ready" => Len(buffered) > 0)
                /\ (phase # "closed" => history = "none")
AtomicInsert == /\ validCommit
                /\ (history = "none" => committed = <<>>)
                /\ (history # "none" => Len(committed) > 0 /\ offset + Len(committed) <= 4)
                /\ (history # "applied" => Keys = InitialKeys)
                /\ (history = "applied" => \A i \in 1..Len(committed) : Keys[offset+i-1] = committed[i][1])
OnlyLocalMotion == \A take \in {buffered,committed} : \A i \in 1..Len(take) : take[i][2] \in LocalPeers
====
