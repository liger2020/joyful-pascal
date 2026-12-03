using System;
using System.Collections.Generic;
using JoyfulPascal.Desktop.Core;
using NUnit.Framework;

namespace JoyfulPascal.Desktop.Tests.EditMode
{
    [TestFixture]
    public sealed class EventBusAndCoreTests
    {
        private readonly struct SampleEvent
        {
            public readonly int Value;

            public SampleEvent(int value)
            {
                Value = value;
            }
        }

        private sealed class DummyService
        {
            public string Name { get; set; }
        }

        private sealed class FakeClock : ISystemClock
        {
            public long UtcNowMs => 1700000000000L;
            public DateTime LocalNow => new DateTime(2026, 11, 19, 12, 0, 0);
            public float RealtimeSinceStartup => 42.5f;
        }

        [Test]
        public void Subscribe_And_Publish_DeliversEventToSubscribers()
        {
            var bus = new CompanionEventBus();
            var received = new List<int>();

            bus.Subscribe<SampleEvent>(e => received.Add(e.Value));
            bus.Subscribe<SampleEvent>(e => received.Add(e.Value * 2));

            bus.Publish(new SampleEvent(7));

            Assert.That(received, Is.EqualTo(new[] { 7, 14 }));
        }

        [Test]
        public void Unsubscribe_StopsFurtherDelivery()
        {
            var bus = new CompanionEventBus();
            int count = 0;
            Action<SampleEvent> handler = _ => count++;

            bus.Subscribe(handler);
            bus.Publish(new SampleEvent(1));
            bus.Unsubscribe(handler);
            bus.Publish(new SampleEvent(2));

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void Publish_IsolatesSubscriberException_SoSubsequentSubscribersExecute()
        {
            var capturedErrors = new List<Exception>();
            var bus = new CompanionEventBus(ex => capturedErrors.Add(ex));
            bool secondCalled = false;

            bus.Subscribe<SampleEvent>(_ => throw new InvalidOperationException("Boom"));
            bus.Subscribe<SampleEvent>(_ => secondCalled = true);

            Assert.DoesNotThrow(() => bus.Publish(new SampleEvent(99)));
            Assert.That(secondCalled, Is.True);
            Assert.That(capturedErrors.Count, Is.EqualTo(1));
            Assert.That(capturedErrors[0], Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void Publish_IsSnapshotSafe_WhenSubscriberUnsubscribesDuringDispatch()
        {
            var bus = new CompanionEventBus();
            int calls = 0;
            Action<SampleEvent> first = null;
            first = _ =>
            {
                calls++;
                bus.Unsubscribe(first);
            };

            bus.Subscribe(first);
            bus.Subscribe<SampleEvent>(_ => calls++);

            bus.Publish(new SampleEvent(1));
            bus.Publish(new SampleEvent(2));

            Assert.That(calls, Is.EqualTo(3));
        }

        [Test]
        public void CompanionContext_RegistersAndResolvesCoreAndExtensionServices()
        {
            var clock = new FakeClock();
            var bus = new CompanionEventBus();
            var ctx = new CompanionContext(clock: clock, eventBus: bus);
            var dummy = new DummyService { Name = "Ext" };

            ctx.RegisterService(dummy);

            Assert.That(ctx.Clock, Is.SameAs(clock));
            Assert.That(ctx.EventBus, Is.SameAs(bus));
            Assert.That(ctx.TryGetService(out DummyService resolved), Is.True);
            Assert.That(resolved, Is.SameAs(dummy));
            Assert.That(ctx.GetService<ISystemClock>(), Is.SameAs(clock));
        }

        [Test]
        public void CompanionContext_GetService_ThrowsForUnregisteredService()
        {
            var ctx = new CompanionContext();
            Assert.Throws<InvalidOperationException>(() => ctx.GetService<DummyService>());
        }
    }
}
