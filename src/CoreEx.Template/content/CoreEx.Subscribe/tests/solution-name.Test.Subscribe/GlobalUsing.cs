global using AwesomeAssertions;
global using CoreEx;
// #if implement-servicebus
global using CoreEx.Azure.Messaging.ServiceBus;
// #endif
global using CoreEx.Events;
global using CoreEx.Events.Subscribing;
global using CoreEx.Events.Subscribing.Exceptions;
global using CoreEx.Results;
global using Microsoft.Extensions.DependencyInjection;
global using NUnit.Framework;
global using System.Net;
global using UnitTestEx;
global using UnitTestEx.Expectations;
// #if has-data-provider

global using DbMigration = solution-name.Database.Program;
global using TestData = solution-name.Test.Common.TestData;
// #endif
