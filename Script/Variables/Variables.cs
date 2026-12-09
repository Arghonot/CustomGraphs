using System;
using UnityEngine;
using UnityEngine.AI;
using Type = System.Type;

//TODO add event for variable changes ?

namespace CustomGraph
{
    [Serializable]
    [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct)]
    public class StorableType : System.Attribute
    {
        public Type ReferenceType;

        public StorableType(Type reftype)
        {
            ReferenceType = reftype;
        }
    }

    [Serializable]
    public class VariableStorageRoot : ICloneable
    {
        [SerializeField] public string GUID;
        [SerializeField] public string Name;
        [NonSerialized] internal GraphVariables Owner;

        public Action<string> OnUpdateGUID;
        public Action OnRemoveInstance;


        public void setGuid(string to)
        {
            if (Owner != null)
            {
                Owner.SetOwnedGuid(this, to);
                return;
            }
            OnUpdateGUID?.Invoke(to);

            GUID = to;
        }

        // Post-commit observers are independent. A failure cannot reject committed data or
        // prevent later observers such as a bound Blackboard node from updating.
        internal static void NotifyObservers(Action<string> observers, string guid, string operation, Action restore = null)
        {
            if (observers == null) return;
            foreach (Action<string> observer in observers.GetInvocationList())
            {
                try
                {
                    observer(guid);
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"[GraphHelpers] {operation} committed for GUID '{guid}', but observer '{observer.Method.Name}' failed: {error}");
                }
                finally
                {
                    restore?.Invoke();
                }
            }
        }

        public VariableStorageRoot()
        {
            GUID = Guid.NewGuid().ToString();
        }

        public void OnDestroy()
        {
            OnRemoveInstance?.Invoke();
        }

        public override string ToString()
        {
            return string.Join(" ", new string[]
            {
                GUID,
                Name
            });
        }

        public virtual object Clone()
        {
            throw new NotImplementedException();
        }

        public virtual object GetValue()
        {
            throw new NotImplementedException();
        }

        public virtual void SetValue(object newValue)
        {
            throw new NotImplementedException();
        }
    }

    [Serializable]
    public class VariableStorage<T> : VariableStorageRoot
    {
        [SerializeField] public T Value;

        public VariableStorage<T> SetAsCopy(VariableStorage<T> original)
        {
            this.Name = original.Name;
            this.Value = (T)(original.Value);

            return this;
        }

        public override object GetValue()
        {
            return Value;
        }

        public override void SetValue(object newValue)
        {
            Value = (T)newValue;
        }

        public void Set(T newValue)
        {
            Value = newValue;
        }

        public override string ToString()
        {
            return string.Join(" ", new string[]
            {
                GUID,
                Name,
                Value.ToString()
            });
        }

        public override object Clone()
        {
            VariableStorage<T> newVariable = (VariableStorage<T>)Activator.CreateInstance(this.GetType());

            newVariable.Name = Name;
            newVariable.GUID = GUID;
            if (Value is ICloneable cloneable)
                newVariable.Value = (T)cloneable.Clone();
            else
                newVariable.Value = Value; // fallback to shallow copy

            return newVariable;
        }
    }

    #region C# types

    [Serializable]
    [StorableType(typeof(float))]
    public class floatVariable : VariableStorage<float> { }
    [Serializable]
    [StorableType(typeof(long))]
    public class LongVariable : VariableStorage<long> { }
    [Serializable]
    [StorableType(typeof(bool))]
    public class BoolVariable : VariableStorage<bool> { }
    [Serializable]
    [StorableType(typeof(string))]
    public class StringVariable : VariableStorage<string> { }
    [Serializable]
    [StorableType(typeof(double))]
    public class DoubleVariable : VariableStorage<double> { }
    [Serializable]
    [StorableType(typeof(int))]
    public class IntVariable : VariableStorage<int> { }

    #endregion

    #region Unity types

    [Serializable]
    [StorableType(typeof(AnimationCurve))]
    public class AnimationCurveVariable : VariableStorage<AnimationCurve> { }
    [Serializable]
    [StorableType(typeof(NavMeshAgent))]
    public class NavMeshAgentVariable : VariableStorage<NavMeshAgent> { }
    [Serializable]
    [StorableType(typeof(GameObject))]
    public class GameObjectVariable : VariableStorage<GameObject> { }
    [Serializable]
    [StorableType(typeof(Vector3))]
    public class Vector3Variable : VariableStorage<Vector3> { }
    [Serializable]
    [StorableType(typeof(Quaternion))]
    public class QuaternionVariable : VariableStorage<Quaternion> { }
    [Serializable]
    [StorableType(typeof(Transform))]
    public class TransformVariable : VariableStorage<Transform> { }

    #endregion
}
