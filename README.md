# Pgnoli
Pgnoli is a .NET implementation of the PostgreSQL wire protocol v3. 
It gives you some traits to implement your own PostgreSQL compatible servers (and client if there is case [Npgsql](https://github.com/Npgsql/Npgsql) does not fit).

Postgresql wire protocol is actually a general purpose Layer-7 application protocol. It is not bound with SQL, and can be used for any query language, data format or even natural language. It is possible to build a chat bot that use psql as client.

- [X] (De)serialization of messages for Startup flow
- [X] (De)serialization of messages for Simple Query flow
- [X] (De)serialization of messages for Extended Query flow
- [X] (De)serialization of types for binary encoding
- [X] (De)serialization of types for text encoding
- [X] Support of DateStyle for encoding Date/Time related types

![Logo](https://raw.githubusercontent.com/Seddryck/Pgnoli/main/assets/logo/Pgnoli-logo.png)

[About][] | [Quickstart][]

[About]: #about (About)
[Quickstart]: #quickstart (Quickstart)

## About

**Social media:** [![website](https://img.shields.io/badge/website-seddryck.github.io/Pgnoli-fe762d.svg)](https://seddryck.github.io/Pgnoli)
[![twitter badge](https://img.shields.io/badge/twitter%20Pgnoli-@Seddryck-blue.svg?style=flat&logo=twitter)](https://twitter.com/Seddryck)

**Releases:** [![nuget](https://img.shields.io/nuget/v/Pgnoli.svg)](https://www.nuget.org/packages/Pgnoli/)
[![licence badge](https://img.shields.io/badge/License-Apache%202.0-yellow.svg)](https://github.com/Seddryck/Pgnoli/blob/master/LICENSE)

**Dev. activity:** [![GitHub last commit](https://img.shields.io/github/last-commit/Seddryck/Pgnoli.svg)](https://github.com/Seddryck/Pgnoli/commits)
![Still maintained](https://img.shields.io/maintenance/yes/2025.svg)
![GitHub commit activity](https://img.shields.io/github/commit-activity/y/Seddryck/Pgnoli)

**Continuous integration builds:** [![Build status](https://ci.appveyor.com/api/projects/status/80321ajt5beih60f?svg=true)](https://ci.appveyor.com/project/Seddryck/Pgnoli/)
[![Tests](https://img.shields.io/appveyor/tests/seddryck/Pgnoli.svg)](https://ci.appveyor.com/project/Seddryck/Pgnoli/build/tests)
[![CodeFactor](https://www.codefactor.io/repository/github/seddryck/Pgnoli/badge)](https://www.codefactor.io/repository/github/seddryck/Pgnoli)
[![codecov](https://codecov.io/github/Seddryck/Pgnoli/branch/main/graph/badge.svg?token=9ZSJ6N0X9E)](https://codecov.io/github/Seddryck/Pgnoli)
<!--[![FOSSA Status](https://app.fossa.com/api/projects/git%2Bgithub.com%2FSeddryck%2FPgnoli.svg?type=shield)](https://app.fossa.com/projects/git%2Bgithub.com%2FSeddryck%2FPgnoli?ref=badge_shield)-->

**Status:** [![stars badge](https://img.shields.io/github/stars/Seddryck/Pgnoli.svg)](https://github.com/Seddryck/Pgnoli/stargazers)
[![Bugs badge](https://img.shields.io/github/issues/Seddryck/Pgnoli/bug.svg?color=red&label=Bugs)](https://github.com/Seddryck/Pgnoli/issues?utf8=%E2%9C%93&q=is:issue+is:open+label:bug+)
[![Features badge](https://img.shields.io/github/issues/seddryck/Pgnoli/new-feature.svg?color=purple&label=Feature%20requests)](https://github.com/Seddryck/Pgnoli/issues?utf8=%E2%9C%93&q=is:issue+is:open+label:new-feature+)
[![Top language](https://img.shields.io/github/languages/top/seddryck/Pgnoli.svg)](https://github.com/Seddryck/Pgnoli/search?l=C%23)

## Quickstart

The Pgnoli NuGet package includes assemblies for .NET 6, 7, 8, 9, 10 and 11.
Run this command in your project directory to install it.

```bash
dotnet add package Pgnoli
```

To build Pgnoli from source, use the .NET 11 SDK. To run both test suites on
every target, install the .NET 6 through 11 runtimes and run `dotnet test Pgnoli.sln`.
To test a single target, run a command such as `dotnet test Pgnoli.sln -f net8.0`.

The public API supports a server receiving frontend messages and building backend responses. The general backend parser remains internal. The [consumer tests](Pgnoli.ConsumerTests/QuickstartTest.cs) exercise these examples using only the public API.

```csharp
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;
```

Given a byte array `bytes` containing a complete frontend message, parse the first message and use `consumed` to advance to the next one.

```csharp
var parser = new FrontendParser();
var message = parser.Parse(bytes, 0, out var consumed);
if (message is Query query)
    Console.WriteLine(query.Payload.Sql);
```

Build a result with one integer column. Send `schema.GetBytes()` before `row.GetBytes()`.

```csharp
var schema = RowDescription.Message.With<int>("n", EncodingFormat.Binary).Build();
var style = new DateStyleFactory().Instantiate("ISO, YMD");
var handlers = new TypeHandlerFactory(style);
var row = new DataRow.DataRowBuilder(schema.Payload.Fields.ToArray(), handlers)
    .With(42)
    .Build();
```

For messages with fixed or required fields, use direct factories such as `Sync.Create()`, `Query.Create("SELECT 1")`, and `ReadyForQuery.Create('I')`. Each call creates an independent message. Existing builders such as `ReadyForQuery.Idle.Build()` remain supported. Use fluent builders for optional or repeated fields on Bind, Startup, and RowDescription. See [message ownership and type registration](docs/design.md) for more details.
