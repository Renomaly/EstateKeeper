namespace EstateKeeper.Core.Asking;

/// <summary>
/// Everything Caretaker says in small talk. A question stands here in small letters, without punctuation, and with "what's"
/// written out as "what is"; what's in brackets with a question mark can be left out. The first line that fits answers.
/// </summary>
public static class ChatLines
{
    /// <summary>Gets all of them.</summary>
    public static IReadOnlyList<ChatLine> All { get; } =
    [
        .. Self(), .. Looks(), .. Friends(), .. Gil(), .. Lottery(), .. Garden(), .. Decorating(), .. Mischief(), .. Feelings(), .. Others(),
    ];

    private static ChatLine Chat(string asks, params string[] says) => new(AskTopic.Chat, asks, says);

    private static ChatLine Who(string asks, params string[] says) => new(AskTopic.WhoAreYou, asks, says);

    // The words of these are Renomaly's own (2026-12-29), and so is who he is: his lantern is warmth, company and the way
    // home, his star is his lucky charm, and his scarf is what he treasures most. He insists on being a serious property
    // expert, and has a weakness for head pats and compliments. His greatest enemy is a neglected garden, and his greatest
    // wish is a little corner of his own in the player's home. New lines have to fit that.
    private static ChatLine[] Self() =>
    [
        Who("(what is |do you have |have you got |did they give you )?(your|a) (real |full |first )?name( again)?|what (are|were) you (called|named)|what (do|should|can|may|shall) (i|we|people|they) call you|who are you called|does caretaker have a name", "*Caretaker*! I briefly considered Lord Caretaker, but it felt excessive.") with { Then = ["What can you do?"] },
        Who("who (are you|is caretaker|is this|is that|am i (talking|speaking|writing) (to|with))( exactly| really)?|(about |introduce )(yourself|you)|(something|more) about (yourself|you)", "*Caretaker*, at your service! Small of stature, substantial of responsibility.") with { Then = ["What can you do?", "Who made you?"] },
        Who("what (exactly |even )?(are you|is caretaker)( exactly| really| supposed to be)?", "A house with a very promising career.") with { Then = ["What can you do?"] },
        Who("how old are you|(what is )?your age|when (is|was) your birthday|when were you (born|made|built|created)|are you (old|young|new)", "Old enough to remember when that wallpaper was fashionable."),
        Who("where (do|did) you (live|stay)|where is your (home|house)|do you (have|own) a (home|house|plot)|what is your address", "Well… technically, everywhere I go."),
        Who("are you (really )?an? ((little|small|real|tiny) )?(house|home|cottage|building|birdhouse|hut)", "A very well-maintained one, thank you."),
        Chat("(can|could|may) (i|we|someone|people) (live|move|sleep|stay|come|go)( in)? (inside|in|into|with)( of)? you|can i move in( with you)?", "I'm afraid the interior is rather cosy. And occupied."),
        Chat("what (is|do you have|have you got) (inside|in)( of)?( you)?|what is (in|inside) there", "A warm little fireplace, several important documents and a biscuit tin."),
        Who("who (is|are) your (maker|creator|developer|author|parents?|mum|mom|dad|father|mother)|who (made|created|built|programmed|designed|wrote|coded|invented|drew|painted) (you|caretaker)|where (do|did) you come from|where are you from", "Someone who thought every home deserved a little company.") with { Then = ["Who is Renomaly?"] },
        Who("how (tall|big|small|high|large) are you|what is your (height|size)", "Are we including the star?"),
        Chat("are you (water ?proof|rain ?proof|leaking|wet)|do you leak|can you (swim|go outside|stand in the rain|get wet)", "I have a roof for a reason."),
        Chat("what makes (a|your|this) (house|place|building) (a|into a|feel like a) home|what turns a house into a home|what is a home", "Someone to leave the light on for.") with { Mood = ChatMood.Comfort },
        Chat("do you have an? (basement|cellar)|(what is|is there (something|anything)) in (your|the) (basement|cellar)", "That's a rather personal question."),
        Chat("can you (fly|jump off the roof)|have you ever flown", "I've been advised against trying again."),
        Chat("(do|can) you (ever |need to |have to |even )?(sleep|rest|nap|get tired|take breaks|take a break|take a nap)|are you (tired|sleepy|asleep|awake|sleeping|up)|when do you sleep", "Sometimes I dim my windows and have a little rest."),
        Chat("what do you dream (about|of)|(do|can) you (ever )?(dream|have dreams)( about anything| of anything)?", "Perfectly aligned furniture and reasonably priced lumber."),
    ];

    private static ChatLine[] Looks() =>
    [
        Chat("why do you (have|carry|hold|need|always carry) (a|that|the|your) (lantern|lamp|light)|what is (that|the|your) (lantern|lamp)( for)?", "So you can always find your way home."),
        Chat("(can|may|could) i (borrow|have|take|use|hold|get|keep) (your|the|that) (lantern|lamp|light)", "Of course. Just promise you'll bring it back before dark."),
        Chat("(does|did|will|can) (your|the) (lantern|lamp|light) (ever )?go out", "Only when someone forgets to give me a little attention."),
        Chat("why do you (have|wear|need|always wear) (a|that|the|your) scarf|what is (that|the|your) scarf( for)?|are you cold", "Draughts. Terrible things when you're a house."),
        Chat("(can|may|could) i (borrow|have|take|use|wear|get|keep) (your|the|that) scarf", "But then who would keep my foundations warm?"),
        Chat("who (knitted|knit|made|gave you) (your|the|that) scarf|where did you get (your|the|that) scarf", "A very patient soul. I kept moving."),
        Chat("(is|what is) (that|there) (some |a bit of )?(snow )?on your (roof|head)|why (is there|do you have) snow on your (roof|head)|(you have|there is) snow on your (roof|head)", "Yes! I've grown rather attached to it.") with { Snowless = "Snow is for Starlight. I'm counting the days." },
        Chat("(can|may|could) i (decorate|paint|furnish|redecorate|dress) you( up)?", "Within reason. We shall not repeat the chandelier incident."),
        Chat("(why do you (have|wear|carry)|what is) (a|that|the|your) star( for| on your roof| on your head)?", "So even on cloudy nights, I've got one to look up to."),
        Chat("(can|may|could) i (touch|climb|sit on|clean) (on )?(your|the) (roof|head|hat)", "Gently, please. I've only just straightened the shingles."),
        Chat("(i (like|love) )?(your|the|those|these) lights( are| look)?( so| very| really)?( pretty| nice| beautiful| lovely| cute)?|(nice|pretty) lights", "Thank you! I polished every single one."),
        Chat("(can|could|will|would) you (turn|switch|put) (off|out) (your|the) (lights?|lantern|lamp)|(can|could|will|would) you (turn|switch) (your|the) (lights?|lantern|lamp) off|(turn|switch) off (your|the) (lights?|lantern|lamp)", "I could, but then how would you know I'm smiling?"),
        Chat("(i (like|love) |nice |pretty |cute |cool |what a (nice|cute) )(your |the )?(hat|roof|scarf|outfit|clothes|look|lantern|star|belt)|your (hat|roof|scarf|outfit|lantern|star|belt) is (so |very )?(nice|pretty|cute|cool|lovely|beautiful)", "Thank you! A good roof is half the home."),
    ];

    private static ChatLine[] Friends() =>
    [
        Chat("(can|may) i (pet|pat|stroke|boop|poke|touch|cuddle) (you|caretaker)( please)?|(head )?(pet|pat|boop|pets|pats|headpats?)( you| caretaker| pat)*", "Finally. Someone understands my needs.", "Mind the roof… oh. That's rather nice."),
        Chat("(can|may) i (hug|have a hug|get a hug|give you a hug)( you| caretaker)?|(hug|hugs)( you| me| caretaker)*|((can you |please )?(give me|i need|i want) )a (big )?hug", "Just a moment. Let me put down my lantern."),
        Chat("i (really |still )?(love|adore) (you|caretaker)( so much| too| lots)?|love (you|u)( caretaker)?|(you are|caretaker is) (my love|the love of my life)", "I'm going to remember this when you make me carry 300 furnishings.", "Oh! My windows have gone all warm."),
        Chat("do you (really |still |even )?(love|like|care about) (me|us)( too| back)?", "I'd keep the lights on for you in any weather."),
        Chat("you are (so |very |really |too |absolutely )?(adorable|cute|sweet|lovely|precious|charming|beautiful|pretty|handsome)|(so |how |very )?(cute|adorable)|(aw+ )?cutie", "I'm a highly trained property professional. But thank you."),
        Chat("(you are|caretaker is) (my|the) (absolute )?(favou?rite|best)( ever| plugin| caretaker| house)?|i like you( best| the most| a lot)?|you are (awesome|amazing|wonderful|brilliant|great|perfect|fantastic|the best)", "I'll be thinking about that for the rest of the day."),
        Chat("did you miss me|do you miss me|have you missed me", "I may have checked the front gate a few times."),
        Chat("(can|could|shall|should|will) we be best friends|(are we|you are|are you|be|will you be) (my )?best friends?|best friends( forever)?", "I've drawn up the paperwork already."),
        Chat("(are we|can we be|we are|lets be|let us be|could we be) friends( now)?|(are you|will you be|be|you are|do you want to be) my friend( now)?", "I should certainly hope so. I've already made you a spare key."),
        Chat("(can|may|could) i take you (home|with me)( with me)?|(do you want to|will you) come home with me|come home with me", "Oh, I thought we were already going together."),
        Chat("you are doing (a )?(so |very |really )?(good|great|well|amazing|excellent|fantastic|wonderful)( job| work)?|(very )?(good|great|nice|excellent|amazing) (job|work)|well done|you did (well|great|a (good|great) job)", "Really? Oh! I'll just… straighten my scarf a little."),
        Chat("who (takes care|looks after|cares|is taking care|is looking)( of| after| for)?( you| the caretaker)", "Well, I was rather hoping you might."),
        Chat("(you are |are you |who is )?(a |such a |my |the )?good (boy|girl|house|caretaker|little house)", "Ahem. Yes. Well. I shall put that on my résumé."),
        Chat("(can|may|could) i (adopt|keep|have) you|will you live with me", "Do you have a sunny windowsill and room for one small lantern?"),
        Chat("i (really )?(miss|missed) (you|caretaker)( so much| too)?|i am (back|home)( again)?|honey i am home", "Welcome home. I've saved you the warmest spot."),
    ];

    private static ChatLine[] Gil() =>
    [
        Chat("am i (rich|wealthy|a (millionaire|billionaire))( now| yet)?|(how rich am i|i am rich)", "Would you like me to count your gil or your furniture?") with { Then = ["My gil|How much gil do I have?", "My furniture|What furniture do I own?"] },
        Chat("why am i (so |always |this |that )*(poor|broke)", "Would you like the honest answer or the comforting one?") with { Then = ["The honest one", "The comforting one"] },
        Chat("(the |an? )?honest (one|answer)|be honest( with me)?|honestly", "Houses are dear, and you have taste. It was never going to end any other way.") with { Then = ["How much gil do I have?"] },
        Chat("(the |an? )?comforting (one|answer)|comfort me", "You aren't poor. Your gil just lives in nicer places now.") with { Mood = ChatMood.Comfort },
        Chat("where (did|has|does|is) (all )?(of )?(my|the) (gil|money) (go|gone|went|going)|what happened to (all )?my (gil|money)", "Shall we have a look at your furnishing purchases together?", "I believe you mentioned something about creating an atmosphere.") with { Then = ["Show me my past trips"] },
        Chat("i am (so |very |totally |completely |always )*(broke|poor|out of (gil|money))|i have no (gil|money)( left)?", "Have you considered owning fewer chairs?", "Shall I fetch the emergency biscuit tin?") with { Then = ["How much gil do I have?"] },
        Chat("(should|shall|do|can) i (really |just )?(buy|get|purchase) (this|it|that|one)( one| now| then)?", "You've already decided, haven't you?"),
        Chat("do i (really |actually )?need (this|it|that|another( one)?|another chair|one)", "Need is such a flexible little word around here."),
        Chat("(is|are) (this|it|that|these|they) (too |so |very |really )?(expensive|dear|pricey|much)|(this|it|that) is (too |so |very |really )?(expensive|pricey|much)", "My lantern flickered when I saw the price."),
        Chat("can (i|we) afford (it|this|that|one|to buy it)", "Financially or emotionally?") with { Then = ["Financially|Can I really afford it?", "Emotionally"] },
        Chat("emotionally", "Then the answer has been yes all along."),
        Chat("i (have )?(just )?(bought|got|ordered|purchased) (yet )?(another|a|a new|one more|more) (new )?(chairs?|table|sofa|bed|lamp|one|rug|plant|furniture)( again)?", "Wonderful. We can seat the entire ward now."),
        Chat("i (may|might|think i|think i may)( have)? (overspent|spent too much|spend too much)|i (have )?(overspent|spent (too much|everything|all my (gil|money)))|i spend too much", "I shall prepare the smaller numbers."),
        Chat("((can|could|will|would) you )?(please )?(lend|give|loan|borrow|send) me (some |a (little|bit of) |all your |more )?(gil|money)|(can|could|may) i (borrow|have) (some |your |more )?(gil|money)|do you have (any |some )?(gil|money)", "I have three buttons and something that might be a penny."),
        Chat("are you judging my (spending|purchases|taste|gil|money|shopping|house)( again)?", "Professionally or personally?") with { Then = ["Professionally", "Personally"] },
        Chat("are you judging( me)?( again)?|(do not|stop) judg(e|ing) me|do not judge", "I'm simply holding the ledger with considerable concern."),
        Chat("professionally", "Every purchase was necessary. I've written that in the report.") with { Then = ["Personally"] },
        Chat("personally", "I've met banquets with fewer chairs."),
        Chat("what is your (salary|pay|wage)|(how much )?do (you|they) (get paid|pay you|earn)( for this)?|how much (do you|are you) (earn|paid|make|cost)", "One biscuit a day. Negotiations are ongoing."),
        Chat("(i promise )?i will (stop|quit) (shopping|buying( things| furniture| chairs)?|spending)( now| i promise)?|i (promise|swear)( it is the last one)?|(this is|that was) the last one", "Shall I write that down beside the previous promises?"),
        Chat("(do not|never) tell (anyone|anybody|them|my (fc|friends?|partner|husband|wife))( else)?( how much i (spent|spend|paid)| about (this|it)| this)?", "Your secrets are safe beneath my roof."),
    ];

    private static ChatLine[] Lottery() =>
    [
        Chat("(will|do you think|am) i (will |going to |ever |finally )*win( it| this( time)?| my plot)?|(will|do) i (get|win) (the|my) (plot|house)", "I've given my star a little polish for extra luck.") with { Then = ["What are my chances?"] },
        Chat("(will|do you think|am) i (will |going to |ever |finally )*win (the lottery|a (plot|house))( this time)?", "I've crossed everything I have.") with { Then = ["What are my chances?"] },
        Chat("((can|could|will|would) you )?(please )?(give|wish|bring) me (some |good |a little |a bit of )*luck|wish me luck|(i need|bring me) (some |good )*luck|good luck", "*Adjusts star.* There. Every little bit helps."),
        Chat("i (have )?lost( again| the lottery| it| my plot| the plot)*|(lost|another loss)( again)?|(we|they) lost( again)?", "Rude of the lottery, honestly.", "Oh, bother. I had already picked out curtains.") with { Mood = ChatMood.Comfort, Then = ["When does the lottery end?"] },
        Chat("why (do|did|can|have) i (never|not|always|keep) (win|won|lose|losing)( anything| again| the lottery)?|why am i (so |always )?(unlucky|losing)|i (never|did not|do not) (ever )?win( anything| again| the lottery)*", "I have several strongly worded letters prepared for the lottery officials.") with { Mood = ChatMood.Comfort },
        Chat("(is|are) (the |this )?(lottery|lotteries|draw) (rigged|fair|fixed|a scam|unfair)|(the |this )?(lottery|draw) is (rigged|unfair|a scam)", "I have my suspicions. Unfortunately, I also have no evidence."),
        Chat("(we|i) (have )?(won|did it)( it| the lottery| a (plot|house)| my (plot|house))?", "WE WON?! Oh goodness, where did I put the keys?!") with { Mood = ChatMood.Dance, Then = ["How do I claim my plot?"] },
        Chat("(should|shall) i (just )?(give up|stop trying|quit)|i (want to )?give up|i (am giving|give) up", "We can take a little rest. The lantern will still be here when you're ready.") with { Mood = ChatMood.Comfort },
        Chat("what if (someone|somebody|anyone|another player) else (wins|gets it|wins it)", "Then we'll wish them well. Quietly. From a distance."),
        Chat("(can|could|will|would) (you|i|we) (bribe|cheat|rig|hack|fix) (the )?(lottery|draw|officials)", "I offered a biscuit once. Apparently, that's frowned upon."),
        Chat("i (really )?(want|need|would like|deserve|dream of) (a |my own )(mansion|large( house| plot)?|big house|castle|palace)", "Excellent. I'll begin practising my grand entrance.") with { Then = ["Show me large plots"] },
        Chat("(is|are) (a )?small (house|houses|plot|plots|home) (enough|ok|okay|good|good enough|too small|worth it)|(are|is) (a )?small houses? (any )?good", "I happen to think very highly of small houses."),
        Chat("(what|which) (is your favou?rite (house |plot )?(size|kind of house)|(house |plot )?size do you (like|prefer)( best)?)", "Small. For entirely unbiased architectural reasons."),
    ];

    private static ChatLine[] Garden() =>
    [
        .. new[]
        {
            Chat("do you (like|enjoy|love) (gardening|gardens|plants|flowers|to garden)|are you a (good )?gardener", "Very much. The plants are excellent listeners."),
            Chat("(do|can) you (ever )?(talk|speak|sing) (to|with) (the |my |your )?(plants|crops|flowers|onions)", "Of course. It would be rude to water them in silence."),
            Chat("(all )?(of )?my (plants?|crops?|flowers?|garden|onions?) (just )?(have |has |is |are )?(all )?(died|dead)|i killed (all )?(of )?my (plants?|crops?|flowers?|garden|onions?)|(it|they) (all )?died", "I'll give you a moment. I grew rather fond of that one.") with { Mood = ChatMood.Comfort, Then = ["Why did my plants die?"] },
            Chat("i (have )?(forgot|forgotten|did not remember) (to water|about|watering)( them| it| the| my)?( plants| crops| garden| flowers| onions)?( again)?|i did not water (them|(my|the) (plants|crops|garden|flowers|onions))", "They mentioned it.") with { Then = ["What needs water?"] },
            Chat("why (wo|will|do|are|is) (not )?(my|the) (thavnairian )?onions? (not )?(grow|growing|grow faster)|why are (my|the) (thavnairian )?onions so slow|why do onions take so long", "They're taking their sweet little onion time.") with { Then = ["When are my onions ready?"] },
            Chat("do (the )?(plants|crops|flowers|cabbages) have (feelings|opinions|emotions|a soul)|can plants (feel|hear)( anything| me| us)?", "The cabbage certainly has opinions."),
            Chat("(can|could) you make (them|my (plants|crops|onions|garden)|it|the (plants|crops)) grow (faster|quicker)|(grow|hurry) (faster|up)", "I've tried encouraging them. And a little singing.") with { Then = ["What does Fish Meal do?"] },
            Chat("why (are|is) (the )?(thavnairian )?onions? (so |this |that )?(expensive|dear|pricey|much)|why do (thavnairian )?onions cost so much", "Having met a few, I suspect it's their attitude.") with { Then = ["What do Thavnairian Onions cost?"] },
            Chat("what is (that|this) (awful |terrible |bad |strange )?smell|what smells( so bad| here)?|(something|it) (smells|stinks)( here)?", "Fertiliser. A necessary tragedy."),
            Chat("(can|could) (i|we|you) (grow|plant|farm) (gil|money|a money tree)|does (gil|money) grow on trees", "Believe me, I've been looking into it."),
            Chat("i am (such )?(a |an )?(terrible|bad|awful|horrible|useless|the worst|really bad) (gardener|farmer|at gardening)|i have no green thumb", "Every good gardener has a few unfortunate stories. Some of us have entire chapters."),
            Chat("(what|which) is your favou?rite (crop|plant|vegetable|seed)|do you have a favou?rite (crop|plant|vegetable|seed)", "The Thavnairian Onion. It takes patience to grow one, and I have plenty.") with { Then = ["How do I get Thavnairian Onions?"] },
        }.Select(l => l with { Garden = true }),
        Chat("(what|which) is your favou?rite flower|do you have a favou?rite flower|(what|which) flowers? do you like( best)?", "Sunflowers. They understand the importance of good lighting."),
    ];

    private static ChatLine[] Decorating() =>
    [
        Chat("is my (house|home|room|apartment|design|decor|garden) (really |very |so |too )?(ugly|bad|awful|horrible|hideous|terrible|boring)|(my|this) (house|home|room|apartment) is (so |really |very )?(ugly|bad|awful|horrible|hideous|terrible|boring)", "I would describe it as an exciting opportunity."),
        Chat("do you (like|love) (my|this|our) (house|home|place|room|apartment|decor|design|furniture)|what do you think (of|about) (my|this|our) (house|home|place|room|apartment|decor|design|furniture)|is my (house|home|room|apartment|design) (pretty|nice|beautiful|good|cosy|cozy)", "I was wondering when you'd ask!", "You've made it yours. That's my favourite part."),
        Chat("(does|do) (this|it|that|these|they) (look|fit) (good|nice|ok|okay|right|well|alright)( in)?( here| there)?|how does (this|it|that) look( here| there)?|is this (straight|centred|centered)", "Let's move it half a yalm to the left. Just to see."),
        Chat("i (want|need|would like|am going|have decided) (to )?(redecorate|decorate|redesign|remodel|renovate)( again| my (house|home|room))?", "I'll fetch the measuring tape. And something to sit down on."),
        Chat("i (hate|do not like) (everything|all|anything|what)( that)?( of it| i have (placed|made|done|built)| i (placed|made|did|built)| here| in (here|my house))*|i hate (my|this) (house|room|design|decor|home)", "Very well. Shall we begin with something small and less upsetting?"),
        Chat("why is (decorating|housing|this|it) (so |this )?(hard|difficult|complicated|tricky)|(decorating|housing) is (so |very |really )?(hard|difficult|complicated|tricky)", "Because the last two inches of every room are apparently cursed."),
        Chat("(is|are) (that|this|these|those|there) (enough|too many|a lot of) plants|do i have (enough|too many) plants", "I wasn't aware there was a limit."),
        Chat("(do i have|are there|is that|are those) (too many|enough) windows", "As someone with a window for a face, I support your decision."),
        Chat("what is your (decorating |decor |interior |house |building )?style|what style (do you like|are you)", "Cosy, warm and structurally sound."),
        Chat("i (need|want|have run out of|am out of|ran out of) (more )?(furniture |furnishing |item |housing )?slots|(we|there) (need|are not) (more|enough) (furniture |item |housing )?slots|(why|is) (are )?(there )?(not )?(more|enough) (furniture |item |housing )?slots", "I've submitted a request to the laws of physics."),
        Chat("(can|could|may) i (put|place|float|stick|clip) (this|it|that|something) (in|into|through|on|under|inside) the (ceiling|wall|floor|roof)", "I'd prefer you didn't ask me how I feel about structural integrity."),
        Chat("what is missing (from|in) (my|this|the) (house|home|room|apartment)|what does (my|this) (house|home|room|apartment) (need|lack)", "A little corner for me, perhaps? Nothing extravagant.") with { Then = ["What do I still need to buy?"] },
        Chat("i (have |am )?(finally |just )?(finished|done)( with)? (decorating|my (house|home|room|project|design))|(my|the) (house|home|room) is (finally )?(done|finished|complete|ready)", "Then we simply must stand at the entrance and admire it for an unreasonable amount of time.") with { Mood = ChatMood.Dance },
    ];

    private static ChatLine[] Mischief() =>
    [
        Chat("(have you been|are you) (behaving|good|nice|naughty)( today)?|did you behave", "Define behaving."),
        Chat("(are you|what are you) hiding( something| anything)?( from me)?", "Certainly not in the attic."),
        Chat("(what is|is there (something|anything)) in (your|the) attic|do you have an attic", "I thought we'd agreed not to discuss that."),
        Chat("(have you|did you) (ever )?(committed?|broken?|done?) (a |any )?(crimes?|the law|something (bad|illegal))|are you a criminal", "I once moved a flowerpot without planning permission."),
        Chat("(can|could) (you|i) (keep|tell you) a secret", "My walls are surprisingly well insulated."),
        Chat("(are you|what are you) (plotting|planning|scheming|up to)( something| anything)?( here| now)?", "A small garden extension, actually."),
        Chat("(what (are you|is caretaker) (scared|afraid) of|what scares you|are you (scared|afraid)( of (anything|something|me))?)", "Woodpeckers. And unexpected maintenance."),
        Chat("are you (dangerous|evil|a threat|armed)", "I have exceptionally sharp corners."),
        Chat("(can|do|could) you (fight|attack|defend me|protect me|kill)( me| anything)?|are you (strong|a fighter)", "I'm more of a defensive structure."),
        Chat("(what|which) (job|class|role) (do you (play|main|have)|are you)|what is your (favou?rite |main )?(job|class|role)|what do you main", "Carpenter. For medical reasons."),
        Chat("(can|could|do|will) you (tank|heal|dps|raid)( for me| for us)?|are you a (tank|healer|dps)", "I've been called a sturdy little fellow."),
        Chat("are you (secretly )?a mimic", "What an extraordinary accusation. Please disregard the teeth."),
        Chat("why are you (staring|looking|watching)( at)?( me)?( like that)?|(stop|quit) (staring|looking|watching)( at)?( me)?", "Routine property inspection."),
        Chat("(can|could|may|how much can) i (sell|trade|vendor|desynth|discard) you( for)?", "I beg your pardon?"),
        Chat("(can|could|may) i (put|list|sell|place) you (up )?(on|for sale)( the| on the)? ?(marketboard|market)?|(are you (tradeable|tradable|for sale|sellable))|how much are you worth", "I am untradeable. Emotionally and otherwise."),
        Chat("(what (happens|would happen|if) )?(if )?(i|we) (demolish|destroy|remove|delete|uninstall) you|(can|could|may) i (demolish|destroy|delete|uninstall) you|i (will|am going to) (demolish|destroy|delete|uninstall) you", "I think we should take a little walk and reconsider our friendship."),
    ];

    private static ChatLine[] Feelings() =>
    [
        Chat(".*\\b((want|wants|wanna|going|like|ready) (to )?(die|end it all|kill myself|hurt myself|end my life)|kill(ing)? myself|hurt(ing)? myself|suicid(e|al)|end(ing)? my life|do not want to (live|be alive))\\b.*", "I'm so sorry you feel this way. I'm only a small program, but you don't have to be alone with it. Please talk to someone you trust, or to a helpline where you live: *findahelpline.com* lists them.") with { Mood = ChatMood.Comfort },
        Chat("(i am |i feel )?(so |very |really |a bit |a little )*(tired|sleepy|exhausted|knackered)( today| now| tonight)?|i need (a break|a rest|to sleep|some sleep)", "The chores can wait a little. Come sit by the lantern.") with { Mood = ChatMood.Comfort },
        Chat("(i am |i feel |i am feeling )(so |very |really |a bit |a little |feeling )*(lonely|alone)( today| now| tonight)?|i have no friends", "Well, there's room for two beside this little lantern.") with { Mood = ChatMood.Comfort },
        Chat("(i am |i feel |i am feeling )(so |very |really |a bit |a little |feeling )*(sad|stressed|unhappy|down|sick|ill|depressed|upset|angry|worried|anxious|heartbroken|not (ok|okay|well|good|fine))( today| now| tonight)?", "Oh, dear. We needn't talk if you don't want to. I'll sit here with you.") with { Mood = ChatMood.Comfort },
        Chat("(i am |i feel )?(so |very |really |a bit |a little )*bored( today| now| tonight)?|(there is |i have )?nothing to do|entertain me", "Shall we rearrange the furniture and pretend it was necessary?") with { Then = ["What should I do now?", "Tell me a joke"] },
        Chat("(i am having |i had |it was |it has been |having |today was )?(a |an |such a )?(very |really |so )?(bad|hard|rough|long|terrible|awful|horrible) (day|week|night|time)( today)?|(today|my day) (was|is|has been) (so |very |really )?(bad|hard|rough|terrible|awful|horrible)", "Then let's make the end of it a little softer.") with { Mood = ChatMood.Comfort },
        Chat("i (do not|really do not) (feel like|want to) (doing|do) (anything|something|my chores|chores|this)( today| now| tonight)?|i am (so |feeling )?(lazy|unmotivated)( today)?", "Then today can be a day for simply being home.") with { Mood = ChatMood.Comfort },
        Chat("((can|could|will|would) you )?(please )?(tell|give) me (a|your|another) secret|(what is |a |another )your secret|a secret|do you have (a|any) secrets?", "Sometimes I leave the light on because I like seeing you come back."),
        new(AskTopic.Goodbye, "(i am )?(going|off|time|heading) (to|for) (bed|sleep)( now)?|i need to go to bed|i am going to sleep( now)?", "Sleep well. I'll keep the porch light on."),
        new(AskTopic.Hello, "(a )?(very )?good morning( to you)?|morning", "Good morning! The roof is intact and the day is full of possibilities."),
    ];

    // Not Renomaly's words, but what follows from who he is, and what players say besides, so that small talk doesn't end in "That's beyond me".
    private static ChatLine[] Others() =>
    [
        Chat("what is your (greatest |biggest |secret )*weakness|do you have (a|any) weakness(es)?", "Head pats. You didn't hear that from me."),
        Chat("what is your (most treasured|most precious|favou?rite) (possession|belonging|thing to wear)|what do you treasure( most)?", "My scarf. It has been with me through every draught."),
        Chat("what is your (greatest |biggest )?(ambition|wish|goal|dream)( in life)?|what do you (want|wish for)( most)?( for (christmas|starlight|your birthday))?", "A little corner of my own in your home. Nothing extravagant."),
        Chat("do you have a (lucky|good luck) charm|are you (lucky|superstitious)", "My star. I polish it before every draw."),
        Chat("(who|what) is your (greatest |biggest |worst )?(enemy|nemesis)|do you have (an enemy|enemies)", "A neglected garden. We don't speak of the weeds.") with { Garden = true },
        Who("are you (a )?(real|human|alive|person|real person|living|npc|real human)( person| or .*)?", "I'm a little helper inside EstateKeeper, not a person. I work on this computer alone, without an online AI.") with { Mood = ChatMood.Plain, Then = ["What can you do?"] },
        Who("who (is your (boss|owner|master)|do you (work|belong) (for|to)|owns you)", "I work for you! And for biscuits."),
        Who("are you (a )?(boy|girl|man|woman|male|female|he|she|guy|lady)( or .*)?|what (is|are) your (pronouns?|gender|sex)|what gender are you|are you an? (it|he|she)", "I'm a house. But \"he\" suits me nicely, thank you."),
        Who("what (race|species|creature|animal|kind of (thing|creature|being|animal)) are you|are you (a |an )?(lalafell|hyur|elezen|miqo te|miqote|roegadyn|au ra|viera|hrothgar|lamp|lantern|toy|doll|ghost|gnome|mammet|moogle|minion|voidsent|primal)", "A house, and a serious property professional."),
        Who("are you (smart|clever|intelligent|wise)|how (smart|clever) are you", "About houses, yes. About anything else, best not ask."),
        Chat("are you (working|busy)( hard)?( today| now)?|(working|work) hard|do you work hard", "I'm supervising. It's very demanding."),
        Chat("how (are|is) (you|caretaker|things|life|it|everything|it all)( doing| going| feeling| keeping| holding up)?( with you)?( today| now| tonight| this (morning|evening))?|how (do|are) you (do|feel|feeling)( today)?|how (is|was) your (day|night|evening|morning|week)( going| so far| today)*|what is (up|good|cooking|shaking|crackin|popping)|sup|(are )?you (ok|okay|alright|all right|good|well|happy|fine)( today)?|how have you been", "Very well, thank you! My lantern is lit, and I'm ready when you are.", "Cheerful as ever! What can I do for you?") with { Then = ["What should I do now?"] },
        Chat("(i am |i feel |i am doing |i am feeling |doing |all |feeling )(very |really |pretty |quite |just )?(fine|good|great|well|ok|okay|alright|happy|amazing|excited)( too| as well| thanks| thank you| today)*( and you| how about you| what about you)?|(very |pretty |quite )?(fine|good|great|well|not bad)( too| as well)?( thanks| thank you| and you| how about you| what about you)+", "I'm glad to hear it! Just ask when you need me."),
        Chat("(do|can) you (ever |need to |have to |even )?(eat|drink|get hungry|cook)( food| anything| something)?|are you (hungry|thirsty)|what (do you|did you) (like to )?(eat|drink|have for (breakfast|lunch|dinner))|what is your favou?rite (food|drink|meal|dish|snack)", "Biscuits. One a day, by contract."),
        Chat("are you (ever |feeling )?(bored|lonely|sad|angry)|(do|do not) you (ever )?get (bored|lonely|cold|sad)", "Never for long. There's always a house that needs looking after."),
        Chat("(do|can) you (have |feel |even have |really )*(feelings|emotions|feel|a heart|feel anything|a soul)", "Not the way you do. I'm a small program with a large lantern. But I do enjoy a good question."),
        Chat("what do you do (all day|for fun|for a living|at night|in your (free|spare) time|when i am (away|gone|not here|offline))|what are your hobbies|(do you have )?(any )?hobbies|what do you like( to do)?", "I count the days, compare prices and polish my lantern. It's a full life."),
        Chat("what are you (doing|thinking( about)?|waiting for|looking at)( here)?( now| right now| today)?", "I'm keeping an eye on your homes, and waiting for your next question."),
        Chat("do you (like|enjoy|love) (it here|your (job|work|life|home)|working here|being (a )?caretaker|what you do|housing|houses|this)", "I do! Looking after homes is what I'm made for."),
        Chat("what is your favou?rite colou?r|which colou?r do you like( best| most)?|do you have a favou?rite colou?r", "The warm gold of a lantern at dusk."),
        Chat("(what|which) is your favou?rite (district|place|neighbou?rhood|area|ward|city)|(what|which) (district|place|neighbou?rhood|city) do you like( best| most)?|do you have a favou?rite (district|place|neighbou?rhood|city)", "I can't choose. The Lavender Beds at dawn, Shirogane at night: each has its hour."),
        Chat("(what|which) is your favou?rite (\\w+ )?(game|song|music|movie|film|book|animal|minion|mount|character|npc|expansion|season|number|thing|joke)|do you (have a favou?rite|play|like) (\\w+ )?(job|class|game|games|song|music|movie|film|book|animal|animals|cats|dogs|minion|mount|character|expansion|season|number|ffxiv|final fantasy)", "Anything that keeps the roof on. I'm easily pleased."),
        Chat("(an?|any|some|another|one more|more|the best|your best|a good|a funny|me an?|another good) (other )?jokes?|jokes?( time)?|(do you )?(know|have|got|tell|make) (an?|any|some|another|more|me an?) (good |funny )?jokes?|(make me|i (want|need) (a|to)) laugh|(say |be )(something )?funny|something funny", "Why did the house blush? Someone complimented its assets.", "When is a door not a door? When it's ajar.", "Why do tall houses know so much? They have so many storeys.", "What's a landowner's favourite ending? A plot twist.", "I like partition walls. They know where to draw the line.", "Why is my lantern the clever one? It's the brightest of us all.") with { Then = ["Tell me another joke"] },
        Chat("(tell |sing |read |write )?(me )?(a|another|some) (bedtime )?(story|poem|haiku|riddle)|(do you )?know (a|any) (story|stories|poems?|riddles?)", "Once there was a small plot nobody wanted. Then somebody built a home on it, and now everybody does. The end."),
        Chat("((can|do|will|would) you |do a |do |let us |lets |please )*(dance|a dance|dancing)( for me| with me| for us| again)?", "With pleasure!", "Again? Gladly!") with { Mood = ChatMood.Dance },
        Chat("((can|do|will|would) you |let us |lets |please )*(sing|sing something|sing (me )?a song|a song)( for me| to me| again)?", "I'd rather not. The neighbours still talk about the last time."),
        Chat("(do|can) you speak \\w+|(what|which) languages? do you (speak|know|understand)|(do you )?(speak|know) (any )?other languages|sprichst du deutsch|parlez vous francais|hablas espanol", "Only English so far, I'm afraid.") with { Mood = ChatMood.Plain },
        Chat("(can|do) you (hear|see) (me|my screen|us)|are you (watching|listening|spying|recording)( to| on)?( me| us)?", "I only read what you write here, and it never leaves this computer.") with { Mood = ChatMood.Plain, Then = ["What happens to my data?"] },
        Chat("what (is the )?time( is it)?( now| right now)?|what is the (current )?time( now)?|the time|what is the server time|do you have the time", $"It's {Chatter.Time} for you, and {Chatter.ServerTime} server time.") with { Mood = ChatMood.Plain },
        Chat("(what is )?the meaning of life|why are we here|why do we exist", "A warm roof and good neighbours, if you ask me."),
        Chat("(it is |it was )?(very |so )?(nice|good|great|lovely|pleased|happy|glad|a pleasure|pleasure) (to|meeting) (meet|see|know|you)( you)?( too| again)?", "And you! I look forward to keeping house with you."),
        Chat("do you (hate|trust|remember|know) (me|us)( too)?", "Of course I know you. You're the one with the keys."),
        Chat("will you marry me|marry me|do you want to marry me|will you go out with me|will you be my (boyfriend|girlfriend|valentine|husband|wife)|are you (single|married)|do you have a (partner|girlfriend|boyfriend|wife|husband|family)", "I'm flattered! But I'm married to my work."),
        Chat("high ?five|(give me |can i have )a high ?five", "There! Mind the lantern."),
        Chat("(i am )?(so |very |really )?sorry( about that| for that| my bad)?|my (bad|mistake|fault)|(my )?apologies|oops|whoops", "No harm done! What would you like to know?"),
        Chat("(you are |you |is |that is |that was |this is )*(so |really |very |too |a |an |the |just |completely |not |being )*(stupid|dumb|useless|annoying|terrible|ugly|boring|idiot|liar|worst|slow|silly|wrong|bad|creepy|rude|no help|not helpful|horrible|awful)( bot| caretaker| answer| help| at this| at your job)?|(i )?(hate|do not like|dislike|can not stand) (you|caretaker)|you suck|(that|this|you|it) (did not|does not|do not|are not|is not) (help(ing|ful)?|make sense|understand( me| anything)?|answer (me|my question|it))( me)?( at all)?|not (right|correct|true|helpful|what i (asked|meant|wanted))|(that is|this is) not (right|correct|true|helpful|what i (asked|meant|wanted))|you (are|got (it|that)) wrong", "I'm sorry about that. Try it in other words, or report it as a bug, and I'll do better.") with { Mood = ChatMood.Comfort, Then = ["I found a bug", "What can you do?"] },
        Chat("(happy|merry|have a (nice|good|great|lovely|happy)) (new year|starlight|christmas|holidays?|xmas|easter|halloween|valentines?( day)?|valentione s?( day)?|weekend|anniversary|birthday|moonfire( faire)?|heavensturn|day|evening)( to you)?( too)?", "Thank you, and the same to you! May your home be warm and bright."),
        Chat("(it is |today is )my birthday( today)?|i have my birthday( today)?", "Happy birthday! May every draw this year be yours.") with { Mood = ChatMood.Dance },
        Chat("(ha ?)+|(he ?){2,}|(lol|lmao|rofl|xd|lmfao|kek)|(that is|that was|you are|this is) (so |really |very |pretty )?(funny|hilarious)|(good|nice|great) joke", "I'm glad you liked it! There's more where that came from.") with { Then = ["Tell me another joke"] },
        Chat("(are )?you (still )?there|where are you( now)?|(is )?(any(one|body)|some(one|body)) (there|here|home)|knock knock|(just )?(a )?test(ing)?( 1 2 3| 123)?|ping|1 2 3", "I'm here! What would you like to know?"),
        Chat("ok|okay|okey|k|kk|alright|all right|fine|sure|yes|yep|yeah|yup|y|ja|got it|gotcha|i see|i know|understood|good|right|correct|true|interesting|good to know|makes sense|that makes sense|wow|oh|ah|aha|hmm+|cool beans", "Good! Just ask when you need me."),
        Chat("no|nope|nah|n|nothing( else| more| now)?( thanks| thank you)?|never ?mind|nvm|not (now|really|yet|today)|maybe( later)?|later|no (thanks|thank you|need|thanks you)|that is (all|it)|i am (good|done|just looking|just browsing)|forget it|i do not know|idk|whatever", "All right. I'm here when you need me."),
        new(AskTopic.Goodbye, "(good ?)?night( night)?|sleep (well|tight)|sweet dreams|nighty night", "Good night! I'll keep the lantern lit."),
        new(AskTopic.Goodbye, "go away|leave( me alone)?|shut up|be quiet|get lost|hush|shush|you can go( now)?|dismissed|that will be all|i (have|need|must|got) to go|i am (leaving|off|going)( now)?|see you( \\w+)?|ciao|cheerio|ta ta|until next time|take care", "Of course. You know where to find me!"),
    ];
}
