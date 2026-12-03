---------------------------- MODULE Playback ----------------------------
EXTENDS Integers, FiniteSets, TLC
CONSTANTS MaxFrame, LastTick
VARIABLES mode, cursor, endKey, marks, repeatOn, elapsed, frame, cycle, finished
vars == <<mode, cursor, endKey, marks, repeatOn, elapsed, frame, cycle, finished>>
Frames == 0..MaxFrame
MaxOf(s) == CHOOSE x \in s : \A y \in s : x >= y
MinOf(s) == CHOOSE x \in s : \A y \in s : x <= y
First == CASE mode = 2 -> 0
           [] mode = 3 -> MaxOf({0} \cup {m \in marks : m <= cursor})
           [] OTHER -> cursor
Later == {m \in marks : m > cursor}
Last == CASE mode = 3 /\ Later # {} -> MinOf(Later) - 1
          [] mode \in {0, 2} -> endKey
          [] OTHER -> MaxOf({cursor, endKey})
LoopStart == IF mode \in {1, 2} THEN 0 ELSE First

Init == /\ mode \in 0..3
        /\ cursor \in Frames /\ endKey \in Frames
        /\ mode = 0 => cursor <= endKey
        /\ mode = 2 => cursor = 0
        /\ marks \in (IF mode = 3 THEN SUBSET Frames ELSE {{}})
        /\ repeatOn \in BOOLEAN
        /\ elapsed = 0 /\ frame = First /\ cycle = 0 /\ finished = FALSE

Tick == /\ elapsed < LastTick
        /\ elapsed' = elapsed + 1
        /\ IF frame < Last THEN
               /\ frame' = frame + 1 /\ UNCHANGED <<cycle, finished>>
           ELSE IF repeatOn THEN
               /\ frame' = LoopStart /\ cycle' = cycle + 1 /\ UNCHANGED finished
           ELSE /\ finished' = TRUE /\ UNCHANGED <<frame, cycle>>
        /\ UNCHANGED <<mode, cursor, endKey, marks, repeatOn>>
Next == Tick \/ (elapsed = LastTick /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars
InRange == /\ First <= Last /\ Last \in Frames /\ frame \in LoopStart..Last
           /\ (cycle = 0 => frame >= First)
           /\ (finished <=> (~repeatOn /\ elapsed > Last - First))

RECURSIVE Mask(_)
Mask(s) == IF s = {} THEN 0 ELSE LET n == MinOf(s) IN 2^n + Mask(s \ {n})
Bit(b) == IF b THEN 1 ELSE 0
Replay == PrintT(<<"play", mode, cursor, endKey, Mask(marks), Bit(repeatOn),
                  elapsed, First, Last, LoopStart, frame, cycle, Bit(finished)>>)

Limits == {-2, -1} \cup (Frames \cup {MaxFrame + 1})
UseLimits(from, to) == from # -1 \/ to # -1
BeginAt(from) == IF from = -1 THEN 0 ELSE from
EndAt(to) == IF to = -1 THEN endKey ELSE to
ValidLimits(from, to) == /\ BeginAt(from) \in Frames
                         /\ EndAt(to) \in Frames
                         /\ BeginAt(from) <= EndAt(to)
ObserveLimits(from, to) ==
    IF ~UseLimits(from, to) THEN <<"transport", from, to, cursor, endKey, 1, cursor, MaxOf({cursor, endKey}), 0>>
    ELSE IF ValidLimits(from, to) THEN <<"transport", from, to, cursor, endKey, 1, BeginAt(from), EndAt(to), BeginAt(from)>>
    ELSE <<"transport", from, to, cursor, endKey, 0, 0, 0, 0>>
TransportReplay == IF mode = 1 /\ ~repeatOn /\ elapsed = 0
    THEN \A from, to \in Limits : PrintT(ObserveLimits(from, to))
    ELSE TRUE
=========================================================================
