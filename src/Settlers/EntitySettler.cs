using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CreateAColony.Settlers;

/// <summary>
/// A colony settler. It is built like a player: the player's seraph model with a look from the player
/// character creator ("extraskinnable"), the player's clothing and armor slots ("seraphinventory", see
/// ColonyManager.Gear.cs), and hand slots from the "settlerhands" behavior (the game's villager inventory). SettlerLooks fills in
/// the player's model, textures and skin parts when the game loads.
/// </summary>
public class EntitySettler : EntityHumanoid
{
    EntityBehaviorVillagerInv? hands;
    Colonies.ColonyManager? manager;

    /// <summary>Holding torches like a player, and the idle fidgets (see SettlerBody).</summary>
    public SettlerBody? Body { get; private set; }

    /// <summary>The tool or weapon the settler works with.</summary>
    public override ItemSlot? RightHandItemSlot => hands?.Inventory[0];
    /// <summary>The offhand item from the tool bar, or a torch in the dark.</summary>
    public override ItemSlot? LeftHandItemSlot => hands?.Inventory[1];

    /// <summary>
    /// A torch or lantern in either hand lights up the ground around the settler, as it does for a player
    /// (EntityPlayer.LightHsv). Burning, it glows as any entity on fire does.
    /// </summary>
    public override byte[]? LightHsv
    {
        get => ColorUtil.MergeLightHSV(HeldLight(RightHandItemSlot), HeldLight(LeftHandItemSlot)) ?? base.LightHsv;
        set => base.LightHsv = value;
    }

    byte[]? HeldLight(ItemSlot? slot)
    {
        if (slot?.Itemstack is not { } stack || World == null) return null;
        var hsv = stack.Collectible.GetLightHsv(World.BlockAccessor, null, stack);
        return hsv != null && hsv[2] > 0 ? hsv : null;
    }

    public override void Initialize(EntityProperties properties, ICoreAPI api, long InChunkIndex3d)
    {
        base.Initialize(properties, api, InChunkIndex3d);
        hands = GetBehavior<EntityBehaviorVillagerInv>();
        if (api.Side == EnumAppSide.Server)
        {
            manager = api.ModLoader.GetModSystem<Colonies.ColonyManager>();
            Body = new SettlerBody(this, manager);
            // 0.215.0 (test 6, bug 15: Ingrid vanished about 120 blocks out): the game only sends a creature to a player
            // within the larger of 128 blocks and its simulation range, so settlers vanished past 128 blocks even with
            // the land in view. Settlers are sent out to SettlerSeenRange (the player must have the land loaded too).
            if (manager.Config.SettlerSeenRange > SimulationRange) SimulationRange = manager.Config.SettlerSeenRange;
        }
        else
        {
            // 0.215.2 (test 6.1, bug 21): when a hat or other worn thing goes on or off, the game rebuilds the model at
            // once, but the head and face stayed black until the settler's next animation redrew it. The look is
            // redrawn again a moment later, when the new clothing and skin are in place, as it is on a player.
            WatchedAttributes.RegisterModifiedListener("wearablesInv", () =>
            {
                foreach (int ms in new[] { 250, 1000 })
                    SafeTimers.Once(api, "Settler look refresh", _ => { if (State != EnumEntityState.Despawned) MarkShapeModified(); }, ms);
            });
        }
    }

    /// <summary>The game calls this every tick on both sides; settlers do their hand poses and fidgets on the server.</summary>
    protected override void HandleHandAnimations(float dt)
    {
        base.HandleHandAnimations(dt);
        Body?.Tick(dt, manager?.Config);
        ResendAnimations(dt);
    }

    float resendTimer;

    /// <summary>
    /// Sends the running animations to players again every few seconds. A player who was too far away misses the
    /// changes, and a settler coming back into view would otherwise glide or stand stiff until its next change.
    /// </summary>
    void ResendAnimations(float dt)
    {
        if (World.Side != EnumAppSide.Server || AnimManager == null) return;
        resendTimer += dt;
        if (resendTimer < 3f) return;
        resendTimer = 0;
        if (AnimManager.ActiveAnimationsByAnimCode.Count > 0) AnimManager.AnimationsDirty = true;
    }

    public override void OnEntitySpawn()
    {
        base.OnEntitySpawn();
        ShowHeldItems();
    }

    public override void OnEntityLoaded()
    {
        base.OnEntityLoaded();
        // Unloaded in the middle of a meal: the food copy goes and the tool comes back.
        if (Api.Side == EnumAppSide.Server)
        {
            AiTaskSettlerEat.PutDownFood(this);
            // A second copy of the same settler from an old save of its land (test 5 bug 5): the stray one goes.
            Api.Event.EnqueueMainThreadTask(() => manager?.CheckDuplicateSettler(this), "createacolony-duplicate");
        }
        ShowHeldItems();
    }

    /// <summary>The plain shape renderer only draws held items when told to, as the game does for its player-like bots.</summary>
    void ShowHeldItems()
    {
        if (World.Side == EnumAppSide.Client && Properties.Client.Renderer is EntityShapeRenderer renderer) renderer.DoRenderHeldItem = true;
    }

    public const string ColonyIdAttr = "createacolony:colonyId";
    public const string CitizenIdAttr = "createacolony:citizenId";

    public string? ColonyId
    {
        get => WatchedAttributes.GetString(ColonyIdAttr);
        set { WatchedAttributes.SetString(ColonyIdAttr, value); WatchedAttributes.MarkPathDirty(ColonyIdAttr); }
    }

    public int CitizenId
    {
        get => WatchedAttributes.GetInt(CitizenIdAttr);
        set { WatchedAttributes.SetInt(CitizenIdAttr, value); WatchedAttributes.MarkPathDirty(CitizenIdAttr); }
    }

    /// <summary>How long a settler task rests after an error before it may run again.</summary>
    const long TaskRestAfterErrorMs = 60_000;

    /// <summary>
    /// B1.0.2 (review fix 2): an error in one of the settler's tasks used to repeat every tick: the game logged it each
    /// time and the settler stood frozen. Now the error is logged once a minute, the task that threw it is stopped and
    /// rests for a minute, and the settler carries on with its other tasks.
    /// </summary>
    public override void OnGameTick(float dt)
    {
        if (Api?.Side != EnumAppSide.Server)
        {
            base.OnGameTick(dt);
            return;
        }
        try
        {
            base.OnGameTick(dt);
        }
        catch (System.Exception e)
        {
            var task = FailingTask(e);
            string who = GetName() ?? "settler";
            SafeTimers.Report(Api, "Settler task " + (task?.GetType().Name ?? "(not a task)") + " of " + who, e);
            if (task == null) return;
            task.RestAfterError(TaskRestAfterErrorMs);
            if (GetBehavior<EntityBehaviorTaskAI>()?.TaskManager is { } tasks)
            {
                var slots = tasks.ActiveTasksBySlot;
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i] != task) continue;
                    try { task.FinishExecute(true); } catch (System.Exception) { /* already failing; just let it go */ }
                    slots[i] = null;
                }
            }
        }
    }

    /// <summary>
    /// The settler task in whose code the error happened (lambdas inside a task count too), or null. Shared code in a
    /// base class (walking, say) does not tell which task called it, so a running task of that kind is taken then.
    /// </summary>
    SettlerTaskBase? FailingTask(System.Exception e)
    {
        if (GetBehavior<EntityBehaviorTaskAI>()?.TaskManager is not { } tasks) return null;
        System.Type? shared = null;
        foreach (var frame in new System.Diagnostics.StackTrace(e, false).GetFrames())
        {
            for (var type = frame.GetMethod()?.DeclaringType; type != null; type = type.DeclaringType)
            {
                if (!typeof(SettlerTaskBase).IsAssignableFrom(type)) continue;
                if (type.IsAbstract)
                {
                    shared ??= type;
                    continue;
                }
                foreach (var t in tasks.AllTasks)
                {
                    if (t is SettlerTaskBase st && st.GetType() == type) return st;
                }
            }
        }
        if (shared == null) return null;
        SettlerTaskBase? running = null;
        foreach (var t in tasks.ActiveTasksBySlot)
        {
            if (t is not SettlerTaskBase st || !shared.IsInstanceOfType(st)) continue;
            if (running != null) return null; // two could have called it: rest neither rather than the wrong one
            running = st;
        }
        return running;
    }

    /// <summary>Armor takes the blow first, and a monster striking a settler calls the guards (see ColonyManager.OnSettlerHurt).</summary>
    public override bool ReceiveDamage(DamageSource damageSource, float damage)
    {
        if (Api.Side == EnumAppSide.Server && Alive && damageSource.Type != EnumDamageType.Heal)
        {
            var colonies = Api.ModLoader.GetModSystem<Colonies.ColonyManager>();
            // The blow is felt first: the alarm, running away, fighting back and calling for help all happen as in a real game.
            damage = colonies.OnSettlerHurt(this, damageSource, damage);
            // Test setting (0.196.0): the colony's settlers can't be hurt. It only stops the damage (0.202.0).
            if (colonies.SettlerUnhurt(this)) return false;
        }
        return base.ReceiveDamage(damageSource, damage);
    }

    /// <summary>Walking speed from the Fitness and Hauling skills; EntityBehaviorColonyCitizen refreshes it every few seconds.</summary>
    public float SkillWalkFactor = 1f;

    /// <summary>Walking on a Pathblock (a road) is faster, by config PathSpeedMultiplier; fit settlers walk faster everywhere.</summary>
    public override double GetWalkSpeedMultiplier(double groundDragFactor = 0.3)
    {
        double multiplier = base.GetWalkSpeedMultiplier(groundDragFactor) * SkillWalkFactor;
        return PathBlocks.SpeedMultiplier != 1f && PathBlocks.StandsOnPath(this) ? multiplier * PathBlocks.SpeedMultiplier : multiplier;
    }
}
