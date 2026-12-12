// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
#nullable enable
using System;

namespace PCL;

/// <summary>A lightweight launch state notification. Consumers must not block or mutate launch state.</summary>
public sealed class LaunchProgressChangedEventArgs : EventArgs {
    public string Stage { get; }
    public string State { get; }
    public string Message { get; }
    public double Progress { get; }

    public LaunchProgressChangedEventArgs(string stage, string state, string message = "", double progress = 0) {
        Stage = stage;
        State = state;
        Message = message;
        Progress = progress;
    }
}
