using System;
using System.Diagnostics.CodeAnalysis;
using SimpleJSON;
using UnityEngine;

public interface IAutomationModule : IEmbodyModule
{
    KeyCode toggleKey { get; set; }
    void KeepToggleKey(KeyCode key);
    JSONStorableBool takeOverVamPossess { get; }
    JSONStorableBool autoArmForRecord { get; }
    void Reset();
}

public class AutomationModule : EmbodyModuleBase, IAutomationModule
{
    public const string Label = "Automation";
    public override string storeId => "Automation";
    public override string label => Label;
    public override bool skipChangeEnabledWhenActive => true;

    public JSONStorableBool takeOverVamPossess { get; } = new JSONStorableBool("TakeOverVamPossess", true);
    public JSONStorableBool autoArmForRecord { get; } = new JSONStorableBool("AutoArmForRecord", false);
    public KeyCode toggleKey
    {
        get { return _toggleKey; }
        set { _toggleKey = value; _sceneFirst.Changed(); }
    }

    private bool headPossessedInVam => !ReferenceEquals(_headControl, null) && _headControl.possessed;
    private bool _headPossessedSinceActivatedByVam;
#if(VAM_GT_1_20_77_0)
    private bool _selectedBeforePossessMode;
#endif
    private FreeControllerV3 _headControl;
    private bool _activatedByVam;
    private KeyCode _toggleKey = KeyCode.None;
    private readonly SceneFirstSettings _sceneFirst = new SceneFirstSettings();

    public override void InitStorables()
    {
        base.InitStorables();
        _sceneFirst.Add("ToggleKey", () => _toggleKey, v => _toggleKey = v);
    }

    // Sets the key without counting it as the scene's choice.
    public void KeepToggleKey(KeyCode key)
    {
        _sceneFirst.ChangeWithoutMarking(() => _toggleKey = key);
    }

    public void Start()
    {
        _headControl = (FreeControllerV3) containingAtom.GetStorableByID("headControl");
    }

    [SuppressMessage("ReSharper", "RedundantJumpStatement")]
    public void Update()
    {
#if(VAM_GT_1_20_77_0)
        // VaM clears the selection when it enters a possess mode.
        if (!inVamPossessMode)
            _selectedBeforePossessMode = SuperController.singleton.GetSelectedAtom() == context.containingAtom;
#endif

        if (context.embody.activeJSON.val)
        {
#if(VAM_GT_1_20_77_0)
            if (inVamPossessMode && context.replacesVamPossession)
            {
                SuperController.singleton.SelectModeOff();
                context.embody.Deactivate();
                return;
            }
#endif
        }
        else
        {
            if (headPossessedInVam)
            {
                context.embody.ActivateManually();
                _activatedByVam = true;
                return;
            }

#if(VAM_GT_1_20_77_0)
            // Otherwise Embody starts when VaM possesses the head (above).
            if (takeOverVamPossess.val && context.replacesVamPossession)
            {
                if (inVamPossessMode)
                {
                    // The Take Over toggle is only offered on a Person.
                    if (context.containingAtom.type == "Person" && (_selectedBeforePossessMode || SuperController.singleton.GetSelectedAtom() == context.containingAtom))
                    {
                        SuperController.singleton.SelectModeOff();
                        context.embody.ActivateManually();
                        return;
                    }
                }
            }
#endif

            if (!LookInputModule.singleton.inputFieldActive && toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
            {
                context.embody.ActivateManually();
                return;
            }
        }

        if (_activatedByVam && context.embody.activeJSON.val)
        {
            // Passenger, and Trackers without the head, never possess the head, so wait until it has been possessed once.
            if (_headControl.possessed)
            {
                _headPossessedSinceActivatedByVam = true;
            }
            else if (_headPossessedSinceActivatedByVam)
            {
                context.embody.Deactivate();
                return;
            }
        }

        if (Input.GetKeyDown(KeyCode.Escape) || toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
        {
            context.embody.Deactivate();
            return;
        }
    }

#if(VAM_GT_1_20_77_0)
    private static bool inVamPossessMode =>
        SuperController.singleton.currentSelectMode == SuperController.SelectMode.Possess
        || SuperController.singleton.currentSelectMode == SuperController.SelectMode.PossessAndAlign
        || SuperController.singleton.currentSelectMode == SuperController.SelectMode.TwoStagePossess;
#endif

    public override void StoreJSON(JSONClass jc, bool toProfile, bool toScene)
    {
        base.StoreJSON(jc, toProfile, toScene);

        _sceneFirst.StoreJSON(jc, toProfile, toScene);
        if (toProfile)
        {
            autoArmForRecord.StoreJSON(jc);
            takeOverVamPossess.StoreJSON(jc);
        }
    }

    public override void RestoreFromJSON(JSONClass jc, bool fromProfile, bool fromScene)
    {
        base.RestoreFromJSON(jc, fromProfile, fromScene);

        _sceneFirst.RestoreFromJSON(jc, fromProfile, fromScene);

        if (fromProfile)
        {
            autoArmForRecord.RestoreFromJSON(jc);
            takeOverVamPossess.RestoreFromJSON(jc);
        }
    }

    public void Reset()
    {
        _activatedByVam = false;
        _headPossessedSinceActivatedByVam = false;
    }

    public override void ResetToDefault()
    {
        base.ResetToDefault();
        _sceneFirst.ResetToDefault();
        takeOverVamPossess.SetValToDefault();
        autoArmForRecord.SetValToDefault();
    }
}
