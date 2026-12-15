---- MODULE VmcCapture ----
EXTENDS Integers, Sequences

VARIABLES phase, current, offset, buffered, committed, history, mode, body, scene
vars == <<phase, current, offset, buffered, committed, history, mode, body, scene>>
Frames == 0..3
Modes == {"insert", "overwrite", "layer", "fit"}
LocalPeers == {"loopback", "lan"}
Original == [f \in Frames |-> IF f = 2 THEN "old" ELSE "rest"]
Initial == [base |-> Original, expression |-> Original, layer |-> {}, mark |-> 2]
CanPlace(m) == /\ offset \in Frames /\ offset + Len(buffered) <= 4
               /\ (m = "insert" /\ offset <= Initial.mark => Initial.mark + Len(buffered) <= 3)
               /\ (m = "fit" => body /\ offset = 1)
               /\ (m = "layer" => body)
Apply(m, take) ==
    LET shifted == m = "insert" /\ offset <= Initial.mark
        first == IF m = "fit" THEN 1 ELSE offset
        last == IF m = "fit" THEN 1 ELSE offset + Len(take) - 1
        other == [f \in Frames |-> IF m # "insert" \/ f < first THEN Original[f]
                                   ELSE IF f <= last THEN Original[first] ELSE Original[f - Len(take)]]
        values == [f \in Frames |->
            IF f \in first..last THEN take[IF m = "fit" THEN Len(take) ELSE f - first + 1][1]
            ELSE other[f]]
    IN [base |-> IF body /\ m # "layer" THEN values ELSE other,
        expression |-> IF body THEN other ELSE values,
        layer |-> IF m = "layer" THEN {<<f, values[f]>> : f \in first..last} ELSE {},
        mark |-> IF shifted THEN Initial.mark + Len(take) ELSE Initial.mark]

Init == /\ phase = "closed" /\ current = TRUE /\ offset = 0 /\ body \in BOOLEAN
        /\ buffered = <<>> /\ committed = <<>> /\ history = "none" /\ mode = "insert" /\ scene = Initial
Open == /\ phase = "closed" /\ history = "none" /\ phase' = "setup" /\ current' = TRUE
        /\ UNCHANGED <<offset, buffered>>
Listen == /\ phase = "setup" /\ current /\ phase' = "recording"
          /\ UNCHANGED <<current, offset, buffered>>
Receive(peer) == /\ phase = "recording" /\ Len(buffered) < 2
                 /\ \E pose \in {"a", "b"} :
                       buffered' = IF peer \in LocalPeers THEN Append(buffered, <<pose, peer>>) ELSE buffered
                 /\ UNCHANGED <<phase, current, offset>>
Stop == /\ phase = "recording" /\ phase' = IF buffered = <<>> THEN "setup" ELSE "ready"
        /\ UNCHANGED <<current, offset, buffered>>
Fail == /\ phase = "recording" /\ phase' = "setup" /\ buffered' = <<>>
        /\ UNCHANGED <<current, offset>>
Move == /\ phase = "ready" /\ offset' \in -1..4 /\ UNCHANGED <<phase, current, buffered>>
Invalidate == /\ phase # "closed" /\ current /\ current' = FALSE /\ UNCHANGED <<phase, offset, buffered>>
Cancel == /\ phase # "closed" /\ phase' = "closed" /\ buffered' = <<>> /\ UNCHANGED <<current, offset>>
Request == /\ phase = "ready" /\ phase' = "placing" /\ mode' \in Modes
           /\ UNCHANGED <<current, offset, buffered, history, committed, scene>>
Place == /\ phase = "placing" /\ UNCHANGED mode
         /\ IF ~current THEN Cancel /\ UNCHANGED <<history, committed, scene>>
            ELSE IF ~CanPlace(mode) THEN /\ phase' = "ready"
                                         /\ UNCHANGED <<current, offset, buffered, committed, history, scene>>
            ELSE /\ phase' = "closed" /\ history' = "applied" /\ committed' = buffered
                 /\ scene' = Apply(mode, buffered) /\ buffered' = <<>>
                 /\ UNCHANGED <<current, offset>>
Replay == /\ history # "none"
          /\ history' = IF history = "applied" THEN "undone" ELSE "applied"
          /\ scene' = IF history' = "applied" THEN Apply(mode, committed) ELSE Initial
          /\ UNCHANGED <<phase, current, offset, buffered, committed, mode>>
Next == /\ UNCHANGED body
        /\ \/ /\ phase # "placing"
              /\ (Open \/ Listen \/ (\E peer \in LocalPeers \cup {"external"} : Receive(peer))
                   \/ Stop \/ Fail \/ Move \/ Invalidate \/ Cancel)
              /\ UNCHANGED <<history, committed, scene, mode>>
           \/ Request \/ Place \/ Replay
Spec == Init /\ [][Next]_vars
CompleteTake == /\ (phase \in {"setup", "closed"} => buffered = <<>>)
                /\ (phase \in {"ready","placing"} => Len(buffered) > 0)
                /\ (phase # "closed" => history = "none")
AtomicInsert == /\ (history = "none" <=> committed = <<>>)
                /\ (history # "none" => current /\ offset \in Frames /\ offset + Len(committed) <= 4)
                /\ (history # "applied" => scene = Initial)
                /\ (history = "applied" =>
                    /\ scene.mark \in Frames
                    /\ (mode # "insert" => scene.mark = 2)
                    /\ (mode = "insert" /\ offset <= 2 => scene.mark = 2 + Len(committed))
                    /\ (mode = "insert" => (IF body THEN scene.expression ELSE scene.base)[scene.mark] = "old")
                    /\ (mode = "fit" => body /\ offset = 1 /\ scene.base[0] = Original[0] /\
                          scene.base[1] = committed[Len(committed)][1] /\ scene.base[2] = Original[2])
                    /\ (mode = "layer" => body /\ scene.base = Original /\
                          scene.layer = {<<offset+i-1, committed[i][1]>> : i \in DOMAIN committed})
                    /\ (mode \in {"insert","overwrite"} => \A i \in DOMAIN committed :
                          (IF body THEN scene.base ELSE scene.expression)[offset+i-1] = committed[i][1]))
OnlyLocalMotion == \A take \in {buffered,committed} : \A i \in DOMAIN take : take[i][2] \in LocalPeers
Placement == [][
    /\ (phase = "placing" =>
        IF ~current THEN phase' = "closed" /\ history' = "none"
        ELSE IF CanPlace(mode) THEN history' = "applied" /\ committed' = buffered
        ELSE phase' = "ready" /\ UNCHANGED <<buffered, scene, history>>)
    /\ (history = "undone" /\ history' = "applied" => UNCHANGED <<mode, offset, committed>>)
]_vars
====
