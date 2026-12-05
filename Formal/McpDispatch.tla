---------------------------- MODULE McpDispatch ----------------------------
EXTENDS Naturals, Sequences
Calls == 1..3
VARIABLES enabled, queue, active, chooser, pipe, used
vars == <<enabled, queue, active, chooser, pipe, used>>
Init == /\ enabled = TRUE /\ queue = <<>> /\ active = 0 /\ chooser = 0
        /\ pipe = {} /\ used = {}
Accept(c) == /\ enabled /\ c \notin used
             /\ queue' = Append(queue,c) /\ pipe' = pipe \cup {c} /\ used' = used \cup {c}
             /\ UNCHANGED <<enabled,active,chooser>>
Dispatch == /\ enabled /\ active = 0 /\ Len(queue) > 0
            /\ active' = Head(queue) /\ chooser' = active' /\ queue' = Tail(queue)
            /\ UNCHANGED <<enabled,pipe,used>>
Expire == /\ Len(queue) > 0 /\ queue' = Tail(queue) /\ pipe' = pipe \ {Head(queue)}
          /\ UNCHANGED <<enabled,active,chooser,used>>
Finish == /\ active # 0 /\ active' = 0 /\ chooser' = 0 /\ pipe' = pipe \ {active}
          /\ UNCHANGED <<enabled,queue,used>>
Stop == /\ enabled /\ enabled' = FALSE /\ queue' = <<>> /\ pipe' = {}
        /\ UNCHANGED <<active,chooser,used>>
Start == /\ ~enabled /\ enabled' = TRUE /\ UNCHANGED <<queue,active,chooser,pipe,used>>
Next == Dispatch \/ Expire \/ Finish \/ Stop \/ Start \/ (\E c \in Calls : Accept(c))
Spec == Init /\ [][Next]_vars
OneChooser == /\ active = chooser /\ active \notin {queue[i] : i \in DOMAIN queue}
StopCancelsHost == ~enabled => pipe = {} /\ queue = <<>>
NoDispatchOverlap == [][(active # 0 => active' \in {0,active})]_vars
===========================================================================
