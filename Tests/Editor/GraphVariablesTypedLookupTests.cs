using CustomGraph;
using NUnit.Framework;
using UnityEngine;

namespace GraphHelpers.Tests
{
    /// <summary>Review finding F5: TryGetValue&lt;T&gt; succeeds only when the variable's declared type is compatible with T.</summary>
    [TestFixture]
    [Category(GraphHelpersTestGroups.Lookup)]
    public class GraphVariablesTypedLookupTests
    {
        private GraphVariables _store;
        private GameObject _gameObject;

        [SetUp]
        public void SetUp()
        {
            _store = new GraphVariables();
            _store.Add(typeof(string), "NullString", "s-null");
            _store.Add(typeof(string), "Text", "s-text");
            _store.SetValue("s-text", "hello");
            _store.Add(typeof(GameObject), "NullObject", "go-null");
            _store.Add(typeof(GameObject), "Object", "go-set");
            _gameObject = new GameObject("GraphHelpersTypedLookup");
            _store.SetValue("go-set", _gameObject);
            _store.Add(typeof(int), "Number", "i");
            _store.SetValue("i", 3);
            _store.Add(typeof(AnimationCurve), "NullCurve", "curve-null");
            _store.SetValue("curve-null", null);
        }

        [TearDown]
        public void TearDown()
        {
            if (_gameObject != null) Object.DestroyImmediate(_gameObject);
        }

        private static void AssertMiss<T>(GraphVariables store, string guid, string context)
        {
            var snapshot = StoreSnapshot.Capture(store);
            Assert.That(store.TryGetValue(guid, out T value), Is.False, context);
            Assert.That(value, Is.EqualTo(default(T)), context + ": value must be default");
            snapshot.AssertUnchanged(store, context);
        }

        // The review reproduction: a null string requested as a GameObject.
        [Test]
        public void NullValue_OfAnotherReferenceType_IsNotASuccessfulLookup()
        {
            AssertMiss<GameObject>(_store, "s-null", "null string as GameObject");
            AssertMiss<Transform>(_store, "go-null", "null GameObject as Transform");
            AssertMiss<string>(_store, "go-null", "null GameObject as string");
            AssertMiss<AnimationCurve>(_store, "s-null", "null string as AnimationCurve");
            AssertMiss<string>(_store, "curve-null", "null curve as string");
        }

        [Test]
        public void NullValue_OfACompatibleDeclaredType_IsASuccessfulLookup()
        {
            Assert.That(_store.TryGetValue("s-null", out string text), Is.True);
            Assert.That(text, Is.Null);
            Assert.That(_store.TryGetValue("s-null", out object asObject), Is.True, "object is compatible with every declared type");
            Assert.That(asObject, Is.Null);
            Assert.That(_store.TryGetValue("go-null", out GameObject gameObject), Is.True);
            Assert.That(gameObject == null, Is.True);
            Assert.That(_store.TryGetValue("go-null", out Object unityObject), Is.True, "UnityEngine.Object is a base of GameObject");
            Assert.That(unityObject == null, Is.True);
            Assert.That(_store.TryGetValue("curve-null", out AnimationCurve curve), Is.True);
            Assert.That(curve, Is.Null);
        }

        [Test]
        public void NonNullValues_MatchOnlyCompatibleTypes()
        {
            Assert.That(_store.TryGetValue("s-text", out string text), Is.True);
            Assert.That(text, Is.EqualTo("hello"));
            AssertMiss<GameObject>(_store, "s-text", "string as GameObject");

            Assert.That(_store.TryGetValue("go-set", out GameObject gameObject), Is.True);
            Assert.That(gameObject, Is.SameAs(_gameObject));
            Assert.That(_store.TryGetValue("go-set", out Object unityObject), Is.True);
            Assert.That(unityObject, Is.SameAs(_gameObject));
            AssertMiss<Transform>(_store, "go-set", "GameObject as Transform");
            AssertMiss<string>(_store, "go-set", "GameObject as string");
        }

        [Test]
        public void PrimitiveValues_MatchTheirTypeOnly()
        {
            Assert.That(_store.TryGetValue("i", out int number), Is.True);
            Assert.That(number, Is.EqualTo(3));
            Assert.That(_store.TryGetValue("i", out object boxed), Is.True);
            Assert.That(boxed, Is.EqualTo(3));
            AssertMiss<long>(_store, "i", "int as long");
            AssertMiss<float>(_store, "i", "int as float");
            AssertMiss<string>(_store, "i", "int as string");
            AssertMiss<GameObject>(_store, "i", "int as GameObject");
        }

        [Test]
        public void MissingOrNullGuids_AreNotFound_ForEveryRequestedType()
        {
            AssertMiss<string>(_store, "missing", "missing as string");
            AssertMiss<object>(_store, "missing", "missing as object");
            AssertMiss<GameObject>(_store, "missing", "missing as GameObject");
            AssertMiss<int>(_store, "missing", "missing as int");
            AssertMiss<string>(_store, null, "null GUID as string");
            AssertMiss<int>(_store, null, "null GUID as int");
            AssertMiss<object>(_store, "", "empty GUID as object");
        }
    }
}
