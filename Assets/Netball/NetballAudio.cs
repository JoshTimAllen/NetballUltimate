using UnityEngine;

// Plays the match sound effects. The simulation never plays sounds itself; it raises NetballSfx events.
// Clips are assigned in the Inspector (from Assets/Game/sound).
// The ball sounds (pass, shot, catch) come out a little different each time, so a run of passes doesn't sound like the same
// clip over and over. The match music, when one is set, plays quietly under the play and comes up for the cut-scenes and
// full time. Clear matchMusic in the Inspector to play the match without it.
// The crowd (Gregor Quendel's free cheering sounds, from Athletic Games): a murmur under the whole match that rises while a
// shot is in the air, soft cheering as the teams line up, a roar for a goal and a cheer at full time. Clear a crowd clip to
// leave that part out.
public class NetballAudio : MonoBehaviour {
    public AudioClip whistle;
    public AudioClip goal;
    public AudioClip violation;
    public AudioClip fullTime;
    public AudioClip pass;
    public AudioClip shoot;
    public AudioClip catchBall;
    public AudioClip click;

    [Header("Music")]
    public AudioClip matchMusic;
    [Range(0f, 1f)] public float musicInPlay = 0.12f;      // under the play and the crowd, so the whistle and the ball are heard
    [Range(0f, 1f)] public float musicInCutscene = 0.45f;  // line-ups, goals, quarter breaks and full time

    [Header("Crowd")]
    public AudioClip crowdAmbience;    // a seamless loop under the whole match
    public AudioClip crowdLineUp;      // soft cheering while the teams line up
    public AudioClip crowdGoal;        // the roar after a goal
    public AudioClip crowdFullTime;    // the cheer at full time
    public AudioClip crowdReact;       // a quick swell for an interception or a block
    [Range(0f, 1f)] public float crowdInPlay = 0.4f;
    [Range(0f, 1f)] public float crowdShot = 0.65f;      // the murmur rises while a shot is in the air
    [Range(0f, 1f)] public float crowdCheer = 0.8f;

    const int Voices = 6;

    AudioSource source;              // the long clips (goal, full time, whistles), always at their own pitch
    AudioSource[] voices;            // the short ball sounds, taken in turn
    int nextVoice;
    AudioSource music;
    AudioSource crowd;               // the murmur, looping
    AudioSource cheers;              // the line-up cheer, the goal roar and the full-time cheer
    NetballMatch match;
    NetballMatch.Cutscene lastCutscene = NetballMatch.Cutscene.None;
    bool wasFullTime;

    void Awake() {
        source = NewSource();
        voices = new AudioSource[Voices];
        for (int i = 0; i < Voices; i++) voices[i] = NewSource();
    }

    AudioSource NewSource() {
        var s = gameObject.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.spatialBlend = 0f;
        return s;
    }

    public void Setup(NetballMatch m) {
        match = m;
        match.Sfx += Play;
        if (matchMusic != null && music == null) {
            music = NewSource();
            music.clip = matchMusic;
            music.loop = true;
            music.volume = musicInCutscene;
            music.Play();
        }
        if (crowdAmbience != null && crowd == null) {
            crowd = NewSource();
            crowd.clip = crowdAmbience;
            crowd.loop = true;
            crowd.volume = 0f;   // fades in
            // Each match starts somewhere different in the loop
            crowd.time = Random.Range(0f, crowdAmbience.length * 0.9f);
            crowd.Play();
        }
        if (cheers == null) cheers = NewSource();
    }

    void OnDestroy() {
        if (match != null) match.Sfx -= Play;
    }

    // The music eases between its two levels, and the crowd's murmur rises while a shot is in the air. The cheers start with
    // their moments: the line-up and full time here, the goal in Play. Everything pauses with the game (AudioListener.pause)
    void Update() {
        if (match == null) return;
        bool fullTime = match.CurrentPhase == NetballMatch.Phase.FullTime;
        bool cinema = match.CurrentCutscene != NetballMatch.Cutscene.None || fullTime;
        if (music != null) {
            music.volume = Mathf.MoveTowards(music.volume, cinema ? musicInCutscene : musicInPlay, Time.unscaledDeltaTime * 0.6f);
        }
        if (crowd != null) {
            bool shot = match.Ball != null && match.Ball.ShotInFlight;
            float target = shot ? crowdShot : crowdInPlay;
            // The last minute of a close match: the crowd stays half way up to its shot level
            if (!shot && CloseFinish()) target = Mathf.Lerp(crowdInPlay, crowdShot, 0.5f);
            // A team on a run of 3+ goals: the crowd stays up for the next stretch of play
            WatchRun();
            if (!shot && Time.unscaledTime < runSwellUntil) target = Mathf.Max(target, Mathf.Lerp(crowdInPlay, crowdShot, 0.6f));
            crowd.volume = Mathf.MoveTowards(crowd.volume, target, Time.unscaledDeltaTime * (crowd.volume < target ? 1.2f : 0.35f));
        }

        if (match.CurrentCutscene != lastCutscene) {
            lastCutscene = match.CurrentCutscene;
            if (lastCutscene == NetballMatch.Cutscene.LineUp) Cheer(crowdLineUp, 0.75f);
        }
        if (fullTime && !wasFullTime) Cheer(crowdFullTime, 1f);
        wasFullTime = fullTime;
    }

    int runRed, runGreen, run;
    bool runRedLast;
    float runSwellUntil = -1f;

    // Counts goals in a row from the score (a rematch starts it again); the third and on lift the murmur for a while
    void WatchRun() {
        int red = match.RedScore, green = match.GreenScore;
        if (red < runRed || green < runGreen) { runRed = runGreen = run = 0; runSwellUntil = -1f; }
        if (red == runRed && green == runGreen) return;
        bool redScored = red > runRed;
        run = run > 0 && redScored == runRedLast ? run + 1 : 1;
        runRedLast = redScored;
        runRed = red;
        runGreen = green;
        // Long enough to carry through the goal cut-scene and the next centre pass
        if (run >= 3) runSwellUntil = Time.unscaledTime + 14f;
        else runSwellUntil = -1f;
    }

    bool CloseFinish() {
        return match.CurrentPhase == NetballMatch.Phase.Playing && match.Quarter >= match.quarterCount
            && match.QuarterTimeLeft <= 60f && Mathf.Abs(match.RedScore - match.GreenScore) <= 1;
    }

    // The crowd reacts to the moments the match doesn't announce with a sound of its own
    public void WatchMoments(PlayMoments moments) {
        moments.Intercepted += by => Cheer(crowdReact, 0.6f);
        moments.Blocked += () => Cheer(crowdReact, 0.75f);
    }

    void Cheer(AudioClip clip, float share) {
        if (clip != null && cheers != null) cheers.PlayOneShot(clip, crowdCheer * share);
    }

    public void Play(NetballSfx sfx) {
        AudioClip clip = ClipFor(sfx);
        if (clip == null || source == null) return;

        switch (sfx) {
            case NetballSfx.Pass:
                PlayVoice(clip, Random.Range(0.94f, 1.07f), Random.Range(0.8f, 1f));
                return;
            case NetballSfx.Shoot:
                // The same clip as a pass, a little deeper and fuller
                PlayVoice(clip, Random.Range(0.84f, 0.92f), 1f);
                return;
            case NetballSfx.Catch:
                PlayVoice(clip, Random.Range(0.93f, 1.08f), Random.Range(0.85f, 1f));
                return;
            case NetballSfx.Goal:
                Cheer(crowdGoal, 1f);
                break;
        }
        source.PlayOneShot(clip);
    }

    void PlayVoice(AudioClip clip, float pitch, float volume) {
        var voice = voices[nextVoice];
        nextVoice = (nextVoice + 1) % voices.Length;
        voice.Stop();
        voice.pitch = pitch;
        voice.PlayOneShot(clip, volume);
    }

    AudioClip ClipFor(NetballSfx sfx) {
        switch (sfx) {
            case NetballSfx.Whistle: return whistle;
            case NetballSfx.Goal: return goal;
            case NetballSfx.Violation: return violation;
            case NetballSfx.FullTime: return fullTime;
            case NetballSfx.Pass: return pass;
            case NetballSfx.Shoot: return shoot;
            case NetballSfx.Catch: return catchBall;
            case NetballSfx.Click: return click;
        }
        return null;
    }
}
