// Native half of the DesignerFixture.Native test package: a P/Invoke target that proves
// the designer resolves a package's runtimes/<rid>/native/ library.
__attribute__((visibility("default")))
int designer_fixture_native_answer(void)
{
    return 42;
}
