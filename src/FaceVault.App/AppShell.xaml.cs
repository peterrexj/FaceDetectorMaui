using FaceVault.App.Views;

namespace FaceVault.App;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        Routing.RegisterRoute("photo", typeof(PhotoTagPage));
        Routing.RegisterRoute("person", typeof(PersonPage));
        Routing.RegisterRoute("ignored", typeof(IgnoredPeoplePage));
        Routing.RegisterRoute("matches", typeof(PersonMatchesPage));
        Routing.RegisterRoute("merge", typeof(MergeReviewPage));
        Routing.RegisterRoute("unsorted", typeof(UnsortedFacesPage));
        Routing.RegisterRoute("naming", typeof(NamingPage));
        Routing.RegisterRoute("deepmatch", typeof(DeepMatchPage));
        Routing.RegisterRoute("quickconfirm", typeof(QuickConfirmPage));
        Routing.RegisterRoute("folders", typeof(FolderPickerPage));
    }
}
