------------------------ MODULE PostEffectFrames ------------------------
EXTENDS Integers, Sequences

\* Two ticks per document frame. A static exposure of -2 ramps to +2 at
\* frame 2 when keyed. AA holds its static value until its key at frame 1.
Frames == 0..5
Modes == {"edit", "play", "still", "movie"}
Channels == {"exposure", "aa"}
Sources == [mode : Modes, camera : 0..1, look : SUBSET Channels]
Sample(keys, t) ==
    [exposure |-> IF "exposure" \in keys THEN IF t < 4 THEN -2 + t ELSE 2 ELSE -2,
     aa       |-> IF "aa" \in keys /\ t >= 2 THEN "FXAA" ELSE "standard"]
VARIABLES source, at, previous, rendered
vars == <<source, at, previous, rendered>>

Init == /\ source \in Sources /\ at = 0 /\ previous = <<>>
        /\ rendered = Sample(source.look, 0)
Draw(s, f) ==
    /\ source' = s /\ at' = f
    /\ rendered' = Sample(s.look, f)
    /\ previous' = IF s = source /\ s.mode # "still" /\ f >= at /\
                      (s.mode \in {"movie", "play"} \/ f = at)
                   THEN <<source, at>> ELSE <<>>
Next == \E s \in Sources, f \in Frames : Draw(s, f)
Spec == Init /\ [][Next]_vars

NoCrossCut == previous # <<>> => previous[1].camera = source.camera
NoCrossLook == previous # <<>> => previous[1].look = source.look
IsolatedOutput == previous # <<>> => previous[1].mode = source.mode
StillHasNoHistory == source.mode = "still" => previous = <<>>
NoRewind == previous # <<>> => previous[2] <= at
EditSeekResets == source.mode = "edit" /\ previous # <<>> => previous[2] = at
LegacyStatic == source.look = {} => rendered = [exposure |-> -2, aa |-> "standard"]
FractionalRamp == "exposure" \in source.look /\ at \in {1,3} => rendered.exposure = at - 2
HoldToNextKey == rendered.aa = "FXAA" <=> ("aa" \in source.look /\ at >= 2)
IndependentExposure == "exposure" \notin source.look => rendered.exposure = -2
HoldAfterEnd == "exposure" \in source.look /\ at > 4 => rendered.exposure = 2
=========================================================================
