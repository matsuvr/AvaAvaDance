------------------------- MODULE ShaderMaterials -------------------------
EXTENDS Naturals
VARIABLES phase, pack, loaded, receipts, desired, bound, actor, previous, priorLoaded, approved, payloadOK, checked
vars == <<phase,pack,loaded,receipts,desired,bound,actor,previous,priorLoaded,approved,payloadOK,checked>>
Shaders == {1,2}
Models == {1,2}
Sources(s) == IF s = 1 THEN {1} ELSE {1,2}
Ready == {m \in Models : bound[m] = 0 /\ desired[m] \in loaded}
session == <<loaded, receipts, desired, bound, actor>>
request == <<pack, previous, priorLoaded, approved, payloadOK, checked>>
Init == /\ phase = "idle" /\ pack = 0 /\ loaded = {} /\ receipts = {}
        /\ desired \in [Models -> Shaders] /\ bound = [m \in Models |-> 0]
        /\ actor \in Models /\ previous = actor /\ priorLoaded = {}
        /\ approved = FALSE /\ payloadOK = FALSE /\ checked = {}
Begin(s) == /\ phase = "idle" /\ s \notin loaded /\ phase' = "consent"
            /\ pack' = s /\ previous' = actor /\ priorLoaded' = loaded
            /\ approved' = FALSE /\ payloadOK' = FALSE /\ checked' = {}
            /\ UNCHANGED session
Accept == /\ phase = "consent" /\ phase' = "payload" /\ approved' = TRUE
          /\ UNCHANGED <<pack,previous,priorLoaded,payloadOK,checked,session>>
VerifyPack == /\ phase = "payload" /\ phase' = "sources" /\ payloadOK' = TRUE
              /\ UNCHANGED <<pack,previous,priorLoaded,approved,checked,session>>
CheckSource(i) == /\ phase = "sources" /\ i \in Sources(pack) \ checked
                  /\ checked' = checked \cup {i}
                  /\ UNCHANGED <<phase,pack,previous,priorLoaded,approved,payloadOK,session>>
Install == /\ phase = "sources" /\ checked = Sources(pack)
           /\ loaded' = loaded \cup {pack} /\ phase' = "applying"
           /\ UNCHANGED <<receipts,desired,bound,actor,request>>
Apply(m) == /\ phase = "applying" /\ m \in Ready /\ actor' = m
            /\ bound' = [bound EXCEPT ![m] = desired[m]]
            /\ UNCHANGED <<phase,loaded,receipts,desired,request>>
RestoreSelection == /\ phase = "applying" /\ Ready = {} /\ phase' = "receipt"
                    /\ actor' = previous /\ UNCHANGED <<loaded,receipts,desired,bound,request>>
Remember == /\ phase = "receipt" /\ phase' = "complete" /\ receipts' = receipts \cup {pack}
            /\ UNCHANGED <<loaded,desired,bound,actor,request>>
Fail == /\ phase \in {"consent","payload","sources","applying","receipt"}
        /\ phase' = "failed" /\ actor' = previous
        /\ UNCHANGED <<loaded,receipts,desired,bound,request>>
Close == /\ phase \in {"failed","complete"} /\ phase' = "idle" /\ UNCHANGED <<session,request>>
Import(m,s) == /\ phase = "idle" /\ desired' = [desired EXCEPT ![m] = s]
               /\ bound' = [bound EXCEPT ![m] = IF s \in loaded THEN s ELSE 0]
               /\ actor' = m /\ UNCHANGED <<phase,loaded,receipts,request>>
SelectShader(m,s) == /\ phase = "idle" /\ s \in loaded
                     /\ desired' = [desired EXCEPT ![m] = s]
                     /\ bound' = [bound EXCEPT ![m] = s]
                     /\ UNCHANGED <<phase,loaded,receipts,actor,request>>
Next == (\E s \in Shaders : Begin(s)) \/ Accept \/ VerifyPack \/ Install \/ Remember \/ RestoreSelection
        \/ Fail \/ Close \/ (\E i \in {1,2} : CheckSource(i)) \/ (\E m \in Models : Apply(m))
        \/ (\E m \in Models, s \in Shaders : Import(m,s) \/ SelectShader(m,s))
Spec == Init /\ [][Next]_vars
SelectedOnly == [][(\A m \in Models, s \in Shaders : SelectShader(m,s) =>
                    /\ bound'[m] = s /\ s \in loaded /\ actor' = actor
                    /\ \A n \in Models \ {m} : bound'[n] = bound[n])]_vars
CorrectMaterial == \A m \in Models : bound[m] = 0 \/ (bound[m] = desired[m] /\ bound[m] \in loaded)
VerifiedInstall == phase # "idle" /\ pack \in loaded \ priorLoaded =>
                   approved /\ payloadOK /\ checked = Sources(pack)
ConsentAfterLoad == /\ receipts \subseteq loaded
                    /\ (phase \in {"consent","payload","sources"} => loaded = priorLoaded)
                    /\ (phase \notin {"idle","complete"} => pack \notin receipts)
RestoredSelection == phase \in {"receipt","failed","complete"} => actor = previous
CompleteBindings == phase = "complete" => Ready = {} /\ pack \in receipts
=========================================================================
