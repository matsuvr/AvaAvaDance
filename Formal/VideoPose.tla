---- MODULE VideoPose ----
EXTENDS Integers, Sequences

EndTick == 8
TicksPerFrame == 2
FrameLimit == 3
VARIABLES tick, staged, found, current, phase, keys
vars == <<tick, staged, found, current, phase, keys>>

Init == /\ tick = 0 /\ staged = <<>> /\ found = FALSE /\ current = TRUE
        /\ phase = "reading" /\ keys = <<>>

Read ==
    /\ phase = "reading"
    /\ \E stop \in (tick+1)..EndTick, person \in BOOLEAN :
         LET first == (tick + TicksPerFrame - 1) \div TicksPerFrame
             last == (stop + TicksPerFrame - 1) \div TicksPerFrame
             span == [f \in 1..(last-first) |-> <<tick, stop>>]
         IN /\ tick' = stop
            /\ IF last > FrameLimit
                  THEN /\ phase' = "aborted" /\ staged' = <<>> /\ UNCHANGED found
                  ELSE /\ phase' = "reading" /\ staged' = staged \o span
                       /\ found' = (found \/ (person /\ last > first))
    /\ UNCHANGED <<current, keys>>

Invalidate == /\ phase = "reading" /\ current /\ current' = FALSE
              /\ UNCHANGED <<tick, staged, found, phase, keys>>
Abort == /\ phase = "reading" /\ phase' = "aborted" /\ staged' = <<>>
         /\ UNCHANGED <<tick, found, current, keys>>
Finish == /\ phase = "reading" /\ tick > 0 /\ found /\ current
          /\ phase' = "applied" /\ keys' = staged /\ staged' = <<>>
          /\ UNCHANGED <<tick, found, current>>
Done == /\ phase # "reading" /\ UNCHANGED vars
Next == Read \/ Invalidate \/ Abort \/ Finish \/ Done
Spec == Init /\ [][Next]_vars

AtomicApply == /\ (phase = "applied" => (found /\ current /\ Len(keys) > 0))
               /\ (phase # "applied" => keys = <<>>)
               /\ (phase # "reading" => staged = <<>>)
Covers(samples) == \A i \in 1..Len(samples):
    LET t == (i-1)*TicksPerFrame IN samples[i][1] <= t /\ t < samples[i][2]
Timing == /\ Covers(staged) /\ Covers(keys) /\ Len(keys) <= FrameLimit
          /\ (phase = "applied" => Len(keys) = (tick + TicksPerFrame - 1) \div TicksPerFrame)
====
