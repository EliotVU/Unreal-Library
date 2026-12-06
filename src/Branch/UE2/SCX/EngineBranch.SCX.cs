using UELib.Flags;

namespace UELib.Branch.UE2.SCX
{
    public class EngineBranchSCX : DefaultEngineBranch
    {
        public EngineBranchSCX(BuildGeneration generation) : base(BuildGeneration.SCX)
        {
        }

        // Incomplete.
        protected override void SetupEnumPropertyFlags(UnrealPackage package)
        {
            base.SetupEnumPropertyFlags(package);

            if (package.Build == UnrealPackage.GameBuild.BuildName.SC)
            {
                PropertyFlags[(int)PropertyFlag.NoExport] = 0;

                // Overlaps with 'NoTextExport' 0x40000000
                // (not sure if it has this keyword, but the same properties appear with the 'NoTextExport' keyword in SCCT)
                PropertyFlags[(int)PropertyFlag.EditInlineNotify] = 0;
            }
            else if (package.Build == UnrealPackage.GameBuild.BuildName.SCCT_Offline ||
                     package.Build == UnrealPackage.GameBuild.BuildName.SCDA_Offline)
            {
                PropertyFlags[(int)PropertyFlag.Net] = 0x00; // Unknown, SCCT and SCDA have no replication blocks.
                PropertyFlags[(int)PropertyFlag.EditConstArray] = 0x00;
                PropertyFlags[(int)PropertyFlag.Travel] = 0x00;

                PropertyFlags[(int)PropertyFlag.Parm] = 0x020;
                PropertyFlags[(int)PropertyFlag.OutParm] = 0x040;
                PropertyFlags[(int)PropertyFlag.SkipParm] = 0x080;
                PropertyFlags[(int)PropertyFlag.ReturnParm] = 0x100;
                PropertyFlags[(int)PropertyFlag.CoerceParm] = 0x200;
                PropertyFlags[(int)PropertyFlag.Native] = 0x400;
                PropertyFlags[(int)PropertyFlag.Transient] = 0x800;
                PropertyFlags[(int)PropertyFlag.Config] = 0x1000;
                PropertyFlags[(int)PropertyFlag.Localized] = 0x2000;

                //PropertyFlags[(int)PropertyFlag.] = 0x10000; // SoundData
                PropertyFlags[(int)PropertyFlag.CtorLink] = 0x20000; // Overlapped with 'NoTextExport' 0x400000
                PropertyFlags[(int)PropertyFlag.EditConst] = 0; // ??, overtaken by the new CtorLink bit

                PropertyFlags[(int)PropertyFlag.EditInline] = 0x40000;
                PropertyFlags[(int)PropertyFlag.EdFindable] = 0x80000; // presumed
                PropertyFlags[(int)PropertyFlag.EditInlineUse] = 0x100000;
                PropertyFlags[(int)PropertyFlag.Deprecated] = 0x200000;
                //PropertyFlags[(int)PropertyFlag.] = 0x400000; // NoTextExport
                //PropertyFlags[(int)PropertyFlag.] = 0x800000; // NoUcExport
                //PropertyFlags[(int)PropertyFlag.] = 0x1000000; // CinData

                // Displaced
                PropertyFlags[(int)PropertyFlag.DuplicateTransient] = 0x00;
                PropertyFlags[(int)PropertyFlag.NoExport] = 0x00;
                PropertyFlags[(int)PropertyFlag.Button] = 0x00;
                PropertyFlags[(int)PropertyFlag.CommentString] = 0x00;
            }
        }

        protected override void SetupEnumFunctionFlags(UnrealPackage package)
        {
            base.SetupEnumFunctionFlags(package);

            // SCCT
            // 0x100000 = NotInShip
            FunctionFlags[(int)FunctionFlag.Delegate] = 0; // Now where did 'Delegate' go?
        }

        // class flags (attested with SCCT): (see also the Lead branch)
        // 0x20000 = Obsolete
        // 0x80000 = DontSortProp (inheritable)

        protected override void SetupSerializer(UnrealPackage package)
        {
            if (package.LicenseeVersion < 85)
            {
                base.SetupSerializer(package);
                return;
            }

            SetupSerializer<PackageSerializerSCX>();
        }
    }
}
