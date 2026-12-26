// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;
using Lumora.Core.Components.UI.Feedback;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the way to the team from General, so the quick menu's settings get the same rows inside its General fold
public sealed partial class SettingsScreen
{
    private void BuildFeedbackRows(string path)
    {
        Header(path, "Feedback", FeedbackLocale.Section);
        FeedbackRow(path, FeedbackKinds.Bug, FeedbackLocale.HeadBug, FeedbackLocale.RowBug);
        FeedbackRow(path, FeedbackKinds.Feature, FeedbackLocale.HeadFeature, FeedbackLocale.RowFeature);
        FeedbackRow(path, FeedbackKinds.Proposal, FeedbackLocale.HeadProposal, FeedbackLocale.RowProposal);
        FeedbackRow(path, FeedbackKinds.Security, FeedbackLocale.HeadSecurity, FeedbackLocale.RowSecurity);
    }

    // the panel stands in front of you and a beam on the dash never reaches it, so the dash goes
    private void FeedbackRow(string path, string kind, LocaleText label, LocaleText hint)
        => _entries.Add(path, new ListingAction("feedback." + kind, label)
        {
            DetailText = hint,
            ButtonLabel = FeedbackLocale.OpenButton,
            Invoke = () =>
            {
                FeedbackPanel.Open(kind);
                UserspaceDashboard.LocalInstance?.Close();
            },
        });
}
