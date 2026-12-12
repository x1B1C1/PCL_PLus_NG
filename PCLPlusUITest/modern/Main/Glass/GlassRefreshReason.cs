// SPDX-License-Identifier: MPL-2.0
// Copyright (c) 2026 PCL Living Fork contributors.
using System;

namespace PCLLF.Wpf.Glass;

/// <summary>
/// Reasons that may request a shell refresh. The 200 ms timer is only the
/// fallback path; every business event can contribute one or more flags.
/// </summary>
[Flags]
public enum RefreshReason
{
    None = 0,
    Page = 1 << 0,
    Theme = 1 << 1,
    Instance = 1 << 2,
    GameActivity = 1 << 3,
    ToastModal = 1 << 4,
    WindowState = 1 << 5,
    Fallback = 1 << 6,
    Launch = 1 << 7
}
