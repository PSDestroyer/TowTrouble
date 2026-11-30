using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace TowTrouble.Tests
{
    public sealed class RecoveryConfirmationInputTests
    {
        private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        private static void Set(RecoveryHud hud,string field,object value)=>typeof(RecoveryHud).GetField(field,Private).SetValue(hud,value);
        private static void Tick(RecoveryHud hud)=>typeof(RecoveryHud).GetMethod("HandleConfirmationControls",Private).Invoke(hud,null);

        private static void WithDialog(string manufacturer,Action<RecoveryHud,Gamepad,EventSystem,UnityEngine.UI.Button,UnityEngine.UI.Button> check)
        {
            var previous=EventSystem.current;var selection=previous?.currentSelectedGameObject;var previousPad=Gamepad.current;
            var inputFields=typeof(RecoveryInputDevices).GetFields(BindingFlags.Static|BindingFlags.NonPublic);
            var inputState=new object[inputFields.Length];for(int i=0;i<inputFields.Length;i++)inputState[i]=inputFields[i].GetValue(null);
            float timeScale=Time.timeScale;
            string layout="RecoveryConfirmationTest"+manufacturer;
            var scene=EditorSceneManager.NewPreviewScene();var root=new GameObject("Disposable confirmation input");SceneManager.MoveGameObjectToScene(root,scene);
            Gamepad pad=null;
            InputSystem.RegisterLayout("{\"name\":\""+layout+"\",\"extend\":\"Gamepad\"}",name:layout,matches:new InputDeviceMatcher().WithManufacturer(manufacturer).WithProduct("Confirmation test"));
            try
            {
                pad=(Gamepad)InputSystem.AddDevice(new InputDeviceDescription{manufacturer=manufacturer,product="Confirmation test"});
                typeof(RecoveryInputDevices).GetField("activePad",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,pad);
                var owner=new GameObject("Inactive HUD owner");owner.SetActive(false);owner.transform.SetParent(root.transform);
                var hud=owner.AddComponent<RecoveryHud>();hud.Configure(owner.AddComponent<DemoSession>(),null);
                var events=new GameObject("Preview events",typeof(EventSystem));events.transform.SetParent(root.transform);
                var es=events.GetComponent<EventSystem>();
                if(EventSystem.current!=es)typeof(EventSystem).GetMethod("OnEnable",Private).Invoke(es,null);
                EventSystem.current=es;
                UnityEngine.UI.Button Make(string name)
                {
                    var go=new GameObject(name,typeof(RectTransform),typeof(UnityEngine.UI.Button));go.transform.SetParent(root.transform);
                    return go.GetComponent<UnityEngine.UI.Button>();
                }
                var choose=Make("Choose");var cancel=Make("Cancel");
                Set(hud,"page","Confirm");Set(hud,"menuFrame",-1);Set(hud,"confirmationConfirm",choose);Set(hud,"confirmationCancel",cancel);
                InputSystem.QueueStateEvent(pad,new GamepadState());InputSystem.Update();
                check(hud,pad,es,choose,cancel);
            }
            finally
            {
                if(pad!=null)InputSystem.RemoveDevice(pad);
                InputSystem.RemoveLayout(layout);
                if(previousPad!=null&&previousPad.added)previousPad.MakeCurrent();
                var events=root.GetComponentInChildren<EventSystem>();
                if(events!=null)typeof(EventSystem).GetMethod("OnDisable",Private).Invoke(events,null);
                UnityEngine.Object.DestroyImmediate(root);EditorSceneManager.ClosePreviewScene(scene);
                Time.timeScale=timeScale;
                for(int i=0;i<inputFields.Length;i++)inputFields[i].SetValue(null,inputState[i]);
                if(previous!=null){EventSystem.current=previous;previous.SetSelectedGameObject(selection);}
            }
        }

        private static GamepadButton ConfirmButton(Gamepad pad)=>RecoveryInputPrompts.Confirm(pad)==pad.buttonEast?GamepadButton.East:GamepadButton.South;
        private static GamepadButton CancelButton(Gamepad pad)=>RecoveryInputPrompts.Cancel(pad)==pad.buttonSouth?GamepadButton.South:GamepadButton.East;
        private static void Press(RecoveryHud hud,Gamepad pad,GamepadState state)
        {InputSystem.QueueStateEvent(pad,state);InputSystem.Update();Tick(hud);}

        [TestCase("Nintendo","Starter")]
        [TestCase("Nintendo","Board")]
        [TestCase("Nintendo","Settings")]
        [TestCase("Microsoft","Starter")]
        [TestCase("Sony","Starter")]
        public void ConfirmChoosesEvenWhenCancelHadFocus(string manufacturer,string returnPage)
        {
            WithDialog(manufacturer,(hud,pad,es,choose,cancel)=>
            {
                Set(hud,"confirmationReturn",returnPage);
                int chosen=0,cancelled=0;choose.onClick.AddListener(()=>chosen++);cancel.onClick.AddListener(()=>cancelled++);
                es.SetSelectedGameObject(cancel.gameObject);
                Press(hud,pad,new GamepadState().WithButton(ConfirmButton(pad)));
                Assert.That(chosen,Is.EqualTo(1));Assert.That(cancelled,Is.Zero);Assert.That(es.currentSelectedGameObject,Is.Null);
                Assert.That(es.sendNavigationEvents,Is.False);
            });
        }

        [TestCase("Nintendo")]
        [TestCase("Microsoft")]
        [TestCase("Sony")]
        public void CancelCancelsEvenWhenChooseHadFocus(string manufacturer)
        {
            WithDialog(manufacturer,(hud,pad,es,choose,cancel)=>
            {
                int chosen=0,cancelled=0;choose.onClick.AddListener(()=>chosen++);cancel.onClick.AddListener(()=>cancelled++);
                es.SetSelectedGameObject(choose.gameObject);
                Press(hud,pad,new GamepadState().WithButton(CancelButton(pad)));
                Assert.That(chosen,Is.Zero);Assert.That(cancelled,Is.EqualTo(1));Assert.That(es.currentSelectedGameObject,Is.Null);
            });
        }

        [Test] public void OpeningPressMustBeReleasedAndHeldPressCannotRepeat()
        {
            WithDialog("Nintendo",(hud,pad,es,choose,cancel)=>
            {
                int chosen=0;choose.onClick.AddListener(()=>chosen++);Set(hud,"menuRelease",true);
                var held=new GamepadState().WithButton(ConfirmButton(pad));
                Press(hud,pad,held);Assert.That(chosen,Is.Zero);
                Press(hud,pad,new GamepadState());
                Press(hud,pad,held);Tick(hud);Assert.That(chosen,Is.EqualTo(1));
            });
        }

        [Test] public void DpadAndStickCannotSelectADialogAction()
        {
            WithDialog("Nintendo",(hud,pad,es,choose,cancel)=>
            {
                int actions=0;choose.onClick.AddListener(()=>actions++);cancel.onClick.AddListener(()=>actions++);
                es.SetSelectedGameObject(null);
                Press(hud,pad,new GamepadState{leftStick=Vector2.right}.WithButton(GamepadButton.DpadRight));
                Assert.That(es.currentSelectedGameObject,Is.Null);Assert.That(actions,Is.Zero);
            });
        }
    }
}
