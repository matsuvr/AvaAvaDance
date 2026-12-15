-------------------------- MODULE TimelineData --------------------------
EXTENDS Integers, FiniteSets, Sequences, TLC
CONSTANT MaxFrame
VARIABLE sample
Frames == 0..MaxFrame
Bit(b) == IF b THEN 1 ELSE 0
MaxOf(s) == CHOOSE x \in s : \A y \in s : x >= y
MinOf(s) == CHOOSE x \in s : \A y \in s : x <= y
RECURSIVE Mask(_)
Mask(s) == IF s = {} THEN 0 ELSE LET n == MaxOf(s) IN 2^n + Mask(s \ {n})

RoundHalf(n) == IF n >= 0 THEN (n + 1) \div 2 ELSE - ((-n + 1) \div 2)
Dest(f, origin, factor, pin) ==
    IF pin /\ f = 0 THEN 0 ELSE RoundHalf(2 * origin + factor * (f - origin))
Retime(keys, selected, origin, factor, pin) ==
    LET dest(f) == Dest(f, origin, factor, pin)
        dests == {dest(f) : f \in selected}
        value(d) == LET sources == {f \in selected : dest(f) = d}
                    IN IF sources # {} THEN MaxOf(sources) + 1
                       ELSE IF d \in keys \ selected THEN d + 1 ELSE 0
    IN <<"retime", Mask(keys), Mask(selected), origin, factor, Bit(pin),
          IF dests \subseteq Frames THEN 1 ELSE 0, Mask(dests \cap Frames),
          Cardinality(selected) - Cardinality(dests),
          Cardinality(dests \cap (keys \ selected))>>
          \o [i \in 1..(MaxFrame + 1) |-> value(i - 1)]
          \o [i \in 1..(MaxFrame + 1) |-> IF i - 1 \in selected THEN dest(i - 1) ELSE -1]
Bake(first, last, bones, budget) ==
    LET valid == first \in Frames /\ last \in first..MaxFrame /\ bones > 0
                 /\ bones * (last - first + 3) <= budget
    IN <<"bake", first, last, bones, budget, Bit(valid),
           Mask({first - 1, last + 1} \cap Frames), MaxFrame>>
Ripple(keys, at, duration) ==
    LET moved == {IF f >= at THEN f + duration ELSE f : f \in keys}
        valid == at \in Frames /\ duration >= 1 /\ at + duration - 1 <= MaxFrame /\ moved \subseteq Frames
    IN <<"ripple", Mask(keys), at, duration, MaxFrame, Bit(valid), Mask(IF valid THEN moved ELSE keys)>>
VideoFrame(tick, rate, count) ==
    LET nearest == IF tick < 0 THEN 0 ELSE (tick * rate + 30) \div 60
    IN <<"videoFrame", tick, rate, count, IF count > 0 /\ nearest >= count THEN count - 1 ELSE nearest>>
Audio(frame, start, hz, outSample) ==
    LET n == (frame - start) * hz
    IN <<"audio", frame, start, hz, outSample,
        IF n >= 0 THEN n \div 30 ELSE - ((-n) \div 30),
        (1600 * (frame - start) + outSample) * hz>>
Output(w, h, rate) ==
    <<"output", w, h, rate, Bit(w \in 16..4096 /\ h \in 16..4096 /\ w % 2 = 0 /\ h % 2 = 0),
      Bit(rate \in 1..120), Bit(w > 0 /\ h > 0 /\ rate \in 1..120)>>
Backdrop(mode, black, showImage, hasImage, showVideo, hasVideo, grid) ==
    LET picture == CASE showVideo /\ hasVideo -> 3
                     [] showImage /\ hasImage -> 2
                     [] mode = 0 /\ ~black -> 1
                     [] OTHER -> 0
    IN <<"movieBackdrop", mode, Bit(black), Bit(showImage), Bit(hasImage), Bit(showVideo), Bit(hasVideo),
        Bit(grid), picture, Bit(black), Bit(mode = 0 /\ grid)>>
RoundEven(n, d) ==
    LET floor == n \div d
        rest == 2 * (n % d)
    IN IF rest > d \/ (rest = d /\ floor % 2 = 1) THEN floor + 1 ELSE floor
Positive(n) == IF n > 0 THEN n ELSE 1
Thumbnail(w, h) ==
    <<"movieThumbnail", w, h>> \o
    CASE w <= 480 /\ h <= 270 -> <<w, h>>
      [] 480 * h <= 270 * w -> <<480, Positive(RoundEven(480 * h, w))>>
      [] OTHER -> <<Positive(RoundEven(270 * w, h)), 270>>
PreviewDimensions == {16, 18, 32, 240, 270, 360, 480, 640, 720, 1080, 1920, 3840, 4096}

PasteKey(track, layer, source, frame) == [track |-> track, layer |-> layer, source |-> source, frame |-> frame]
PasteDestinations ==
    {PasteKey(0,0,0,0), PasteKey(1,0,0,0), PasteKey(0,0,0,3), PasteKey(0,1,1,2),
     PasteKey(0,1,2,2), PasteKey(0,2,1,2), PasteKey(1,1,1,0), PasteKey(0,1,1,3)}
PasteCode(key) == 1000 * key.track + 100 * key.layer + 10 * key.source + key.frame
RECURSIVE Ordered(_)
Ordered(keys) ==
    IF keys = {} THEN <<>> ELSE LET first == MinOf(keys) IN <<first>> \o Ordered(keys \ {first})
PasteRange(keys, source) ==
    LET frames == {key.frame : key \in {k \in keys : (k.layer # 0) = source}}
    IN IF frames = {} THEN <<-1, -1>> ELSE <<MinOf(frames), MaxOf(frames)>>
Pasted(keys, duplicate, missing) ==
    LET applied == Ordered({PasteCode(key) : key \in keys})
        inputs == IF duplicate /\ keys # {} THEN Append(applied, Head(applied)) ELSE applied
    IN <<"pasteFeedback", Cardinality(keys), missing>> \o PasteRange(keys, FALSE) \o PasteRange(keys, TRUE) \o inputs
Sizes == {-1, 0, 1, 15, 16, 17, 4094, 4095, 4096, 4097}
Init ==
    \/ \E keys \in SUBSET Frames : \E selected \in SUBSET keys,
          origin \in Frames, factor \in {1,2,4}, pin \in BOOLEAN :
          sample = Retime(keys, selected, origin, factor, pin)
    \/ \E a,b \in -1..(MaxFrame+1), bones \in 0..2, budget \in 0..12 :
          sample = Bake(a,b,bones,budget)
    \/ \E keys \in SUBSET Frames, at \in -1..(MaxFrame+1), duration \in 0..(MaxFrame+1) :
          sample = Ripple(keys, at, duration)
    \/ \E tick \in -1..7, rate \in {24,30,60}, count \in {0,1,3,8} :
          sample = VideoFrame(tick, rate, count)
    \/ \E f,s \in Frames, hz \in {11, 44100, 48000}, n \in {0,1,1599,1600} :
          sample = Audio(f,s,hz,n)
    \/ \E w,h \in Sizes, rate \in {0,1,30,120,121} : sample = Output(w,h,rate)
    \/ \E mode \in 0..2, black,showImage,hasImage,showVideo,hasVideo,grid \in BOOLEAN :
          sample = Backdrop(mode, black, showImage, hasImage, showVideo, hasVideo, grid)
    \/ \E w,h \in PreviewDimensions : sample = Thumbnail(w,h)
    \/ \E keys \in SUBSET PasteDestinations, duplicate \in BOOLEAN, missing \in {0, 2} :
          sample = Pasted(keys, duplicate, missing)
Next == UNCHANGED sample
Spec == Init /\ [][Next]_sample
Replay == PrintT(sample)
=========================================================================
