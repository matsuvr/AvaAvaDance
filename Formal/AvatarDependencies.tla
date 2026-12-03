----------------------- MODULE AvatarDependencies -----------------------
EXTENDS Naturals
Actors == 1..2
Material(a) == a
Texture(a) == a+2
Obsolete(a) == a+5
Assets == 1..7
VARIABLES have, saved, selected, notice, resolved
vars == <<have,saved,selected,notice,resolved>>
Empty == [a \in Actors |-> {}]
TextureRefs(a,r) == {Texture(a)} \cup (IF r THEN {} ELSE {Obsolete(a)})
Needed(a,h,r) == IF Material(a) \notin h[a] THEN {Material(a)}
                 ELSE TextureRefs(a,r) \ h[a]
Merge(a,p) == LET m == p \cap {Material(a)}
                  t == IF Material(a) \in have[a] \cup m THEN p \cap TextureRefs(a,resolved) ELSE {}
              IN have[a] \cup m \cup t
Refresh(h,r) == IF notice # 0 /\ Needed(notice,h,r) = {} THEN 0 ELSE notice
Init == /\ have = Empty /\ saved = Empty /\ selected \in Actors /\ notice = 0 /\ resolved = FALSE
Import(a) == /\ have' = [have EXCEPT ![a] = {}] /\ selected' = a /\ notice' = a
             /\ UNCHANGED <<saved,resolved>>
Add(p) == /\ have' = [a \in Actors |-> Merge(a,p)]
          /\ notice' = Refresh(have',resolved)
          /\ UNCHANGED <<saved,selected,resolved>>
Resolve == /\ ~resolved /\ resolved' = TRUE /\ notice' = Refresh(have,TRUE)
           /\ UNCHANGED <<have,saved,selected>>
Dismiss == /\ notice' = 0 /\ UNCHANGED <<have,saved,selected,resolved>>
Save == /\ saved' = have /\ UNCHANGED <<have,selected,notice,resolved>>
Open == /\ have' = saved /\ notice' = 0 /\ UNCHANGED <<saved,selected,resolved>>
Next == Save \/ Open \/ Dismiss \/ Resolve \/ (\E a \in Actors : Import(a)) \/ (\E p \in SUBSET Assets : Add(p))
Spec == Init /\ [][Next]_vars
Reachable(h) == \A a \in Actors : h[a] \subseteq {Material(a),Texture(a),Obsolete(a)}
                                 /\ (h[a] \cap {Texture(a),Obsolete(a)} # {} => Material(a) \in h[a])
Relevant == Reachable(have) /\ Reachable(saved)
NoticeNeedsAsset == notice = 0 \/ Needed(notice,have,resolved) # {}
KnownShaderUsesDeclaredTextures == resolved => \A a \in Actors : Obsolete(a) \notin Needed(a,have,resolved)
InstallKeepsSelection == [][((Resolve \/ (\E p \in SUBSET Assets : Add(p))) => selected' = selected)]_vars
=========================================================================
