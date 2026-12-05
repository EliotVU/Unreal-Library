using UELib.Flags;

namespace UELib.Branch.UE2.SCX
{
    public class EngineBranchSCX : DefaultEngineBranch
    {
        public EngineBranchSCX(BuildGeneration generation) : base(BuildGeneration.SCX)
        {
        }

        protected override void SetupEnumPropertyFlags(UnrealPackage linker)
        {
            base.SetupEnumPropertyFlags(linker);

            // Repacked from 'Parm' onwards, without 'Net', 'EditConstArray', and 'Travel'.
            PropertyFlags[(int)PropertyFlag.Net] = 0x00; // Unknown, SCCT and SCDA have no replication blocks.
            PropertyFlags[(int)PropertyFlag.EditConstArray] = 0x00;
            PropertyFlags[(int)PropertyFlag.Parm] = 0x20;
            PropertyFlags[(int)PropertyFlag.OutParm] = 0x40;
            PropertyFlags[(int)PropertyFlag.SkipParm] = 0x80;
            PropertyFlags[(int)PropertyFlag.ReturnParm] = 0x100;
            PropertyFlags[(int)PropertyFlag.CoerceParm] = 0x200;
            PropertyFlags[(int)PropertyFlag.Native] = 0x400;
            PropertyFlags[(int)PropertyFlag.Transient] = 0x800;
            PropertyFlags[(int)PropertyFlag.Config] = 0x1000;
            PropertyFlags[(int)PropertyFlag.Localized] = 0x2000;
            PropertyFlags[(int)PropertyFlag.Travel] = 0x00;
            PropertyFlags[(int)PropertyFlag.EditConst] = 0x4000;
            PropertyFlags[(int)PropertyFlag.GlobalConfig] = 0x8000;
            //PropertyFlags[(int)PropertyFlag.] = 0x10000; // SoundData
            PropertyFlags[(int)PropertyFlag.CtorLink] = 0x20000;
            PropertyFlags[(int)PropertyFlag.EditInline] = 0x40000;
            PropertyFlags[(int)PropertyFlag.EditInlineUse] = 0x100000;
            PropertyFlags[(int)PropertyFlag.Deprecated] = 0x200000;
            //PropertyFlags[(int)PropertyFlag.] = 0x400000; // NoTextExport
            //PropertyFlags[(int)PropertyFlag.] = 0x800000; // NoUcExport
            //PropertyFlags[(int)PropertyFlag.] = 0x1000000; // CinData
            PropertyFlags[(int)PropertyFlag.EditInlineNotify] = 0x2000000;

            // Displaced
            PropertyFlags[(int)PropertyFlag.DuplicateTransient] = 0x00;
            PropertyFlags[(int)PropertyFlag.NoExport] = 0x00;
            PropertyFlags[(int)PropertyFlag.Button] = 0x00;
            PropertyFlags[(int)PropertyFlag.CommentString] = 0x00;
        }

        protected override void SetupSerializer(UnrealPackage linker)
        {
            if (linker.LicenseeVersion < 85)
            {
                base.SetupSerializer(linker);
                return;
            }

            SetupSerializer<PackageSerializerSCX>();
        }
    }
}
